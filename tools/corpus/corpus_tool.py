#!/usr/bin/env python3
"""Course corpus tool for the COMP212 Academic Assistant (data pipeline).

  chunk     turn course files (.md .txt .docx .pdf .pptx) into JSONL records the ingester accepts
  validate  check one or more JSONL corpus files (and optionally a benchmark query file) before ingestion

Record format (one JSON object per line, camelCase):
  recordId, courseCode, sourceTitle, category, weekNumber, source, content

The limits below mirror CourseChunkDocument.Validate() in the C# ingester, so a corpus that
passes `validate` will not be rejected by `--ingest` for field-format reasons.

Examples (run from the solution root):
  python tools/corpus/corpus_tool.py chunk notes/week06_linq.docx --course COMP212 --category Lecture --out data/course-chunks.jsonl
  python tools/corpus/corpus_tool.py chunk slides/Week12.pdf --course COMP212 --slides --append --out data/course-chunks.jsonl
  python tools/corpus/corpus_tool.py chunk slides/Week02.pptx --course COMP212 --append --out data/course-chunks.jsonl
  python tools/corpus/corpus_tool.py validate data/*.jsonl --queries data/benchmark-queries.jsonl
"""
from __future__ import annotations

import argparse
import hashlib
import json
import math
import re
import statistics
import sys
from collections import Counter
from dataclasses import dataclass, field
from itertools import groupby
from pathlib import Path

# ---- limits (mirror CourseChunkDocument.Validate) -------------------------------------------
MAX_RECORD_ID = 128
MAX_COURSE = 32
MAX_TITLE = 256
MAX_CATEGORY = 64
MAX_SOURCE = 1024
MAX_CONTENT = 20000
MIN_WEEK, MAX_WEEK = 0, 60
PLACEHOLDER_MARKER = "replace this example with an actual"
REQUIRED_FIELDS = ("recordId", "courseCode", "sourceTitle", "category", "weekNumber", "source", "content")

# ---- chunking defaults ----------------------------------------------------------------------
DEFAULT_MAX_CHARS = 1200   # keeps a chunk well inside an embedding model's context window
DEFAULT_MIN_CHARS = 150    # smaller trailing pieces are merged into the previous chunk
WARN_SHORT = 80
WARN_LONG = 2000
TARGET_RECORDS = 120


# =============================================================================================
# Reading source files into paragraphs: (section heading | None, page number | None, text)
# =============================================================================================
Paragraph = tuple  # (section: str|None, page: int|None, text: str)


def clean_text(text: str, keep_newlines: bool = False) -> str:
    text = text.replace("\u00ad", "").replace("\u200b", "").replace("\r", "")
    text = re.sub(r"[\x00-\x08\x0b\x0c\x0e-\x1f]", "", text)
    if keep_newlines:
        return "\n".join(line.rstrip() for line in text.split("\n")).strip()
    return re.sub(r"\s+", " ", text).strip()


def read_markdown_like(text: str) -> list[Paragraph]:
    """Markdown or plain text. '#' headings become sections; blank lines separate paragraphs;
    fenced code blocks stay together as one paragraph with their line breaks preserved."""
    paragraphs: list[Paragraph] = []
    section: str | None = None
    buffer: list[str] = []
    in_fence = False

    def flush(keep_newlines: bool = False) -> None:
        nonlocal buffer
        if buffer:
            joined = "\n".join(buffer)
            cleaned = clean_text(joined, keep_newlines=keep_newlines)
            if cleaned:
                paragraphs.append((section, None, cleaned))
        buffer = []

    for raw in text.replace("\r\n", "\n").split("\n"):
        line = raw.rstrip()
        if line.lstrip().startswith("```"):
            if not in_fence:
                flush()
                in_fence = True
                buffer.append(line)
            else:
                buffer.append(line)
                flush(keep_newlines=True)
                in_fence = False
            continue
        if in_fence:
            buffer.append(line)
            continue
        heading = re.match(r"^#{1,6}\s+(.*\S)\s*$", line)
        if heading:
            flush()
            section = clean_text(heading.group(1))
        elif not line.strip():
            flush()
        else:
            buffer.append(line)
    flush(keep_newlines=in_fence)
    return paragraphs


def read_docx(path: Path) -> list[Paragraph]:
    try:
        from docx import Document
        from docx.table import Table
        from docx.text.paragraph import Paragraph as DocxParagraph
    except ImportError:
        sys.exit("Reading .docx needs python-docx:  pip install python-docx")

    document = Document(str(path))
    paragraphs: list[Paragraph] = []
    section: str | None = None
    for child in document.element.body.iterchildren():
        tag = child.tag.rsplit("}", 1)[-1]
        if tag == "p":
            paragraph = DocxParagraph(child, document)
            text = clean_text(paragraph.text)
            if not text:
                continue
            style = (paragraph.style.name or "").lower() if paragraph.style is not None else ""
            if style.startswith("heading") or style == "title":
                section = text
                continue
            if style.startswith("list"):
                text = "- " + text
            paragraphs.append((section, None, text))
        elif tag == "tbl":
            table = Table(child, document)
            rows = []
            for row in table.rows:
                cells = [clean_text(cell.text) for cell in row.cells]
                if any(cells):
                    rows.append(" | ".join(cells))
            if rows:
                paragraphs.append((section, None, "\n".join(rows)))
    return paragraphs


def read_pdf(path: Path) -> list[Paragraph]:
    try:
        import pdfplumber
    except ImportError:
        sys.exit("Reading .pdf needs pdfplumber:  pip install pdfplumber")

    paragraphs: list[Paragraph] = []
    with pdfplumber.open(str(path)) as pdf:
        for number, page in enumerate(pdf.pages, start=1):
            text = page.extract_text() or ""
            for block in re.split(r"\n\s*\n", text):
                cleaned = clean_text(block)
                if cleaned:
                    paragraphs.append((None, number, cleaned))
    if not paragraphs:
        sys.exit(f"{path.name}: no extractable text. It may be a scanned PDF; run OCR first.")
    return paragraphs


def read_source(path: Path) -> list[Paragraph]:
    suffix = path.suffix.lower()
    if suffix in (".md", ".markdown", ".txt"):
        return read_markdown_like(path.read_text(encoding="utf-8-sig"))
    if suffix == ".docx":
        return read_docx(path)
    if suffix == ".pdf":
        return read_pdf(path)
    sys.exit(f"Unsupported file type '{suffix}' for {path.name}. Use .md, .txt, .docx or .pdf "
             f"(export PowerPoint slides to PDF first).")


# =============================================================================================
# Chunking
# =============================================================================================
SENTENCE_SPLIT = re.compile(r"(?<=[.!?])\s+")


def split_long(text: str, max_chars: int, level: int = 0) -> list[str]:
    """Split text longer than max_chars on line breaks, then sentences, then words."""
    if len(text) <= max_chars:
        return [text]
    if level == 0:
        parts, joiner = text.split("\n"), "\n"
    elif level == 1:
        parts, joiner = SENTENCE_SPLIT.split(text), " "
    elif level == 2:
        parts, joiner = text.split(" "), " "
    else:  # a single "word" longer than the limit: hard cut
        return [text[i:i + max_chars] for i in range(0, len(text), max_chars)]

    pieces: list[str] = []
    current = ""
    for part in parts:
        if len(part) > max_chars:
            if current:
                pieces.append(current)
                current = ""
            pieces.extend(split_long(part, max_chars, level + 1))
            continue
        candidate = part if not current else current + joiner + part
        if len(candidate) <= max_chars:
            current = candidate
        else:
            pieces.append(current)
            current = part
    if current:
        pieces.append(current)
    return pieces


@dataclass
class Chunk:
    section: str | None
    pages: list[int] = field(default_factory=list)
    parts: list[str] = field(default_factory=list)

    @property
    def text(self) -> str:
        return "\n".join(self.parts)


def overlap_tail(text: str, overlap: int) -> str:
    if overlap <= 0 or len(text) <= overlap:
        return ""
    tail = text[-overlap:]
    cut = re.search(r"\s", tail)
    return tail[cut.end():] if cut else ""


def pack(paragraphs: list[Paragraph], max_chars: int, min_chars: int, overlap: int) -> list[Chunk]:
    chunks: list[Chunk] = []
    current: Chunk | None = None

    def start(section, page, piece, previous: Chunk | None) -> Chunk:
        chunk = Chunk(section=section)
        if previous is not None and previous.section == section and overlap > 0:
            tail = overlap_tail(previous.text, overlap)
            if tail and len(tail) + 1 + len(piece) <= max_chars:
                chunk.parts.append(tail)
        chunk.parts.append(piece)
        if page is not None:
            chunk.pages.append(page)
        return chunk

    # Leave room for the repeated overlap text so a chunk never exceeds max_chars.
    piece_limit = max_chars - overlap - 1 if overlap > 0 else max_chars

    for section, page, text in paragraphs:
        for piece in split_long(text, piece_limit):
            if current is not None and current.section == section and len(current.text) + 1 + len(piece) <= max_chars:
                current.parts.append(piece)
                if page is not None:
                    current.pages.append(page)
            else:
                if current is not None:
                    chunks.append(current)
                current = start(section, page, piece, current)
    if current is not None:
        chunks.append(current)

    merged: list[Chunk] = []
    for chunk in chunks:
        previous = merged[-1] if merged else None
        if (previous is not None and previous.section == chunk.section and len(chunk.text) < min_chars
                and len(previous.text) + 1 + len(chunk.text) <= int(max_chars * 1.25)):
            previous.parts.extend(chunk.parts)
            previous.pages.extend(chunk.pages)
        else:
            merged.append(chunk)
    return merged


# =============================================================================================
# Slide decks (.pptx, or PDFs exported from slides)
# =============================================================================================
MARKER_L1 = set("lnqvüØ§•▪●■◦·*›")  # bullets that PDF extraction turns into letters/symbols
MARKER_L2 = set("o–—-")
PARAGRAPH_BREAK = "\x00"   # sentinel line: pptx paragraphs are already separate
MIN_SLIDE_BODY = 20        # a slide with less text than this (after cleaning) is skipped
FOOTER_SHARE = 0.4         # a line found on at least this share of slides is a footer, not content
MAX_TITLE_LINE = 90        # a longer first line is body text, not a slide title
CODE_START = re.compile(r"^(//|(var|await|using|public|private|class|foreach|return)\s+[\w.<>\[\]]+.*[=(;])")


def looks_like_code(line: str) -> bool:
    return bool(CODE_START.match(line)) or line.endswith((";", "{", "}")) or "=>" in line


@dataclass
class Slide:
    number: int
    title: str | None
    lines: list = field(default_factory=list)    # raw lines; bullet markers are one-character lines
    blocks: list = field(default_factory=list)   # cleaned bullets / paragraphs / code lines


@dataclass
class SlideChunk:
    section: str | None                          # title of the first slide in the chunk
    pages: list = field(default_factory=list)
    texts: list = field(default_factory=list)
    last_title: str | None = None

    @property
    def text(self) -> str:
        return "\n\n".join(self.texts)


def is_marker_or_number(line: str) -> bool:
    stripped = line.strip()
    return (len(stripped) == 1 and stripped in (MARKER_L1 | MARKER_L2)) or bool(re.fullmatch(r"\d{1,3}", stripped))


def read_pdf_slides(path: Path) -> list:
    try:
        import pdfplumber
    except ImportError:
        sys.exit("Reading .pdf needs pdfplumber:  pip install pdfplumber")

    slides = []
    with pdfplumber.open(str(path)) as pdf:
        for number, page in enumerate(pdf.pages, start=1):
            # use_text_flow keeps each text box together (default sorting interleaves columns/diagrams)
            text = page.extract_text(use_text_flow=True) or ""
            lines = [line.rstrip() for line in text.split("\n") if line.strip()]
            title = None
            for index, line in enumerate(lines):
                if is_marker_or_number(line):
                    continue
                if len(line.strip()) <= MAX_TITLE_LINE:
                    title = clean_text(line)
                    lines = lines[:index] + lines[index + 1:]
                break
            slides.append(Slide(number, title, lines))
    return slides


def read_pptx(path: Path) -> list:
    try:
        from pptx import Presentation
    except ImportError:
        sys.exit("Reading .pptx needs python-pptx:  pip install python-pptx")

    presentation = Presentation(str(path))
    slides = []
    for number, slide in enumerate(presentation.slides, start=1):
        title_shape = slide.shapes.title
        title = None
        if title_shape is not None and title_shape.has_text_frame:
            title = clean_text(title_shape.text_frame.text) or None
        lines: list = []

        def walk(shapes) -> None:
            for shape in shapes:
                if shape.shape_type == 6:  # group shape
                    walk(shape.shapes)
                    continue
                if title_shape is not None and shape.shape_id == title_shape.shape_id:
                    continue
                if getattr(shape, "has_table", False) and shape.has_table:
                    for row in shape.table.rows:
                        cells = [clean_text(cell.text) for cell in row.cells]
                        if any(cells):
                            lines.append(" | ".join(cells))
                            lines.append(PARAGRAPH_BREAK)
                elif getattr(shape, "has_text_frame", False) and shape.has_text_frame:
                    is_body = shape.is_placeholder
                    for paragraph in shape.text_frame.paragraphs:
                        text = clean_text(paragraph.text)
                        if not text:
                            continue
                        if is_body:
                            lines.append("l" if paragraph.level == 0 else "o")
                        lines.append(text)
                        lines.append(PARAGRAPH_BREAK)

        walk(slide.shapes)
        slides.append(Slide(number, title, lines))
    return slides


def week_from_slide_text(slides: list) -> int | None:
    """The deck's own label, e.g. 'Week#12' on the title slide."""
    for slide in slides[:2]:
        text = " ".join(([slide.title] if slide.title else []) + [l for l in slide.lines if l != PARAGRAPH_BREAK])
        match = re.search(r"\bweek\s*#?\s*(\d{1,2})\b", text, re.IGNORECASE)
        if match and MIN_WEEK <= int(match.group(1)) <= MAX_WEEK:
            return int(match.group(1))
    return None


def drop_footers(slides: list, strip_patterns: list) -> list:
    """Remove lines repeated on many slides (footers) and lines matching --strip patterns."""
    total = len(slides)
    counts: Counter = Counter()
    for slide in slides:
        counts.update({re.sub(r"\s+", " ", l).strip().lower() for l in slide.lines
                       if l != PARAGRAPH_BREAK and len(l.strip()) > 1})
    footers = set()
    if total >= 6:
        threshold = max(3, math.ceil(FOOTER_SHARE * total))
        footers = {text for text, n in counts.items() if n >= threshold and len(text) <= 120 and not re.fullmatch(r"\d{1,3}", text)}
    patterns = [re.compile(p, re.IGNORECASE) for p in strip_patterns]
    for slide in slides:
        slide.lines = [
            l for l in slide.lines
            if l == PARAGRAPH_BREAK or (
                re.sub(r"\s+", " ", l).strip().lower() not in footers and not any(p.search(l) for p in patterns))
        ]
    return sorted(footers)


def build_blocks(lines: list) -> list:
    """One slide's raw lines -> blocks: a marker line starts a bullet, wrapped lines are joined,
    page numbers are dropped, and code-looking lines keep their own line."""
    blocks: list = []
    current: list = []
    prefix = ""

    def flush() -> None:
        nonlocal current, prefix
        if current:
            blocks.append(prefix + " ".join(current))
        current, prefix = [], ""

    for raw in lines:
        if raw == PARAGRAPH_BREAK:
            flush()
            continue
        line = raw.strip()
        if not line:
            continue
        if len(line) == 1 and line in (MARKER_L1 | MARKER_L2):
            flush()
            prefix = "- " if line in MARKER_L1 else "  - "
            continue
        if re.fullmatch(r"\d{1,3}", line):
            continue
        if looks_like_code(line):
            flush()
            blocks.append(line)
            continue
        current.append(line)
    flush()
    return blocks


def render_slide(slide: Slide, previous_title: str | None) -> str:
    lines = []
    if slide.title and slide.title != previous_title:
        lines.append(slide.title)
    lines.extend(slide.blocks)
    return "\n".join(lines)


def split_slide(slide: Slide, max_chars: int) -> list:
    """A slide longer than max_chars is split between its blocks; the title is repeated in each piece."""
    head = (slide.title + "\n") if slide.title else ""
    room = max(100, max_chars - len(head))
    pieces: list = []
    current: list = []
    size = 0
    for block in slide.blocks:
        for part in split_long(block, room):
            if current and size + len(part) + 1 > room:
                pieces.append(current)
                current, size = [], 0
            current.append(part)
            size += len(part) + 1
    if current:
        pieces.append(current)
    return [head + "\n".join(piece) for piece in pieces]


def pack_slides(slides: list, max_chars: int, min_chars: int):
    chunks: list = []
    skipped: list = []
    current: SlideChunk | None = None

    for slide in slides:
        if len(" ".join(slide.blocks)) < MIN_SLIDE_BODY:
            skipped.append((slide.number, slide.title))
            continue
        text = render_slide(slide, current.last_title if current else None)
        if current is not None and len(current.text) + 2 + len(text) <= max_chars:
            current.texts.append(text)
            current.pages.append(slide.number)
            current.last_title = slide.title or current.last_title
            continue
        if current is not None:
            chunks.append(current)
            current = None
        full = render_slide(slide, None)
        if len(full) <= max_chars:
            current = SlideChunk(slide.title, [slide.number], [full], slide.title)
        else:
            for piece in split_slide(slide, max_chars):
                chunks.append(SlideChunk(slide.title, [slide.number], [piece], slide.title))
    if current is not None:
        chunks.append(current)

    merged: list = []
    for chunk in chunks:
        previous = merged[-1] if merged else None
        if (previous is not None and len(chunk.text) < min_chars
                and len(previous.text) + 2 + len(chunk.text) <= int(max_chars * 1.25)):
            previous.texts.extend(chunk.texts)
            previous.pages.extend(chunk.pages)
            previous.last_title = chunk.last_title or previous.last_title
        else:
            merged.append(chunk)
    return merged, skipped


# =============================================================================================
# Building records
# =============================================================================================
def slugify(text: str, max_len: int) -> str:
    slug = re.sub(r"[^A-Za-z0-9]+", "-", text).strip("-").upper()
    return slug[:max_len].strip("-") or "DOC"


def detect_week(stem: str) -> int | None:
    match = re.search(r"(?:^|[^a-z])(?:week|wk|w)[\s_\-]*0*(\d{1,2})(?!\d)", stem.lower())
    if match:
        week = int(match.group(1))
        if MIN_WEEK <= week <= MAX_WEEK:
            return week
    return None


def pretty_title(stem: str) -> str:
    return re.sub(r"\s+", " ", re.sub(r"[_\-]+", " ", stem)).strip()


def source_label(file_name: str, section: str | None, pages: list[int], unit: str = "page", topic: str | None = None) -> str:
    label = file_name
    if section:
        label += f", section: {section}"
    if pages:
        low, high = min(pages), max(pages)
        label += f", {unit} {low}" if low == high else f", {unit}s {low}-{high}"
    if topic:
        label += f" ({topic[:80]})"
    return label[:MAX_SOURCE]


def build_records(path: Path, args):
    notes: list = []
    suffix = path.suffix.lower()
    display_name = args.source_name or path.name
    use_slides = args.slides or suffix == ".pptx"
    unit = "slide" if suffix == ".pptx" else "page"
    deck_week = None

    if use_slides:
        slides = read_pptx(path) if suffix == ".pptx" else read_pdf_slides(path)
        deck_week = week_from_slide_text(slides)
        removed = drop_footers(slides, args.strip)
        for slide in slides:
            slide.blocks = build_blocks(slide.lines)
            if slide.blocks:  # page number glued to the last line by the PDF text flow
                slide.blocks[-1] = re.sub(rf"\s+{slide.number}$", "", slide.blocks[-1])
        chunks, skipped = pack_slides(slides, args.max_chars, args.min_chars)
        if removed:
            notes.append("removed repeated footer lines: " + "; ".join(repr(r[:60]) for r in removed[:6]))
        if skipped:
            listing = ", ".join(f"{unit} {n}" + (f" ({t[:28]})" if t else "") for n, t in skipped[:12])
            more = f" and {len(skipped) - 12} more" if len(skipped) > 12 else ""
            notes.append(f"skipped {len(skipped)} {unit}(s) with no text besides the title (pictures or code screenshots?): {listing}{more}")
    else:
        paragraphs = read_source(path)
        if args.per_page:
            # Documents with pages: never mix two pages in one chunk.
            chunks = []
            for _, group in groupby(paragraphs, key=lambda paragraph: paragraph[1]):
                chunks.extend(pack(list(group), args.max_chars, args.min_chars, args.overlap))
        else:
            chunks = pack(paragraphs, args.max_chars, args.min_chars, args.overlap)

    week = args.week
    if week is None and deck_week is not None:
        week = deck_week
        notes.append(f"week {week} taken from the deck's title slide (override with --week N)")
    if week is None:
        week = detect_week(path.stem)
    if week is None:
        week = 0
        notes.append(f"no week found for {path.name}; using weekNumber 0 (pass --week N to set it)")
    title = (args.title or pretty_title(path.stem))[:MAX_TITLE]
    stem_for_id = re.sub(r"^(?:week|wk|w)[\s_#\-]*\d+[\s_\-]*", "", path.stem, flags=re.IGNORECASE) or path.stem
    prefix = args.id_prefix or f"{args.course}-W{week:02d}-{slugify(stem_for_id, 20)}"

    records = []
    for index, chunk in enumerate(chunks, start=1):
        if use_slides:
            source = source_label(display_name, None, chunk.pages, unit, chunk.section)
        else:
            source = source_label(display_name, chunk.section, chunk.pages)
        records.append({
            "recordId": f"{prefix}-{index:03d}",
            "courseCode": args.course,
            "sourceTitle": title,
            "category": args.category,
            "weekNumber": week,
            "source": source,
            "content": chunk.text,
        })
    return records, notes


def load_jsonl(path: Path) -> tuple[list[tuple[int, dict]], list[str]]:
    rows: list[tuple[int, dict]] = []
    errors: list[str] = []
    for number, line in enumerate(path.read_text(encoding="utf-8-sig").splitlines(), start=1):
        if not line.strip():
            continue
        try:
            value = json.loads(line)
        except json.JSONDecodeError as exc:
            errors.append(f"line {number}: invalid JSON ({exc.msg})")
            continue
        if not isinstance(value, dict):
            errors.append(f"line {number}: expected a JSON object")
            continue
        rows.append((number, value))
    return rows, errors


def command_chunk(args) -> int:
    if (args.title or args.source_name or args.id_prefix) and len(args.inputs) > 1:
        sys.exit("--title, --source-name and --id-prefix apply to one file at a time; run the tool once per file.")
    for name, limit in (("course", MAX_COURSE), ("category", MAX_CATEGORY)):
        if len(getattr(args, name)) > limit:
            sys.exit(f"--{name} must be at most {limit} characters.")
    if args.week is not None and not (MIN_WEEK <= args.week <= MAX_WEEK):
        sys.exit(f"--week must be between {MIN_WEEK} and {MAX_WEEK}.")

    out_path = Path(args.out)
    existing_ids: set[str] = set()
    if out_path.exists() and not args.dry_run:
        if args.append:
            rows, errors = load_jsonl(out_path)
            if errors:
                sys.exit(f"{out_path} has unreadable lines; fix it first:\n  " + "\n  ".join(errors))
            existing_ids = {row.get("recordId", "") for _, row in rows}
        elif not args.overwrite:
            sys.exit(f"{out_path} already exists. Use --append to add to it or --overwrite to replace it.")

    all_records: list[dict] = []
    for name in args.inputs:
        path = Path(name)
        if not path.is_file():
            sys.exit(f"File not found: {path}")
        records, notes = build_records(path, args)
        sizes = [len(r["content"]) for r in records]
        print(f"{path.name}: {len(records)} chunks "
              f"(chars min {min(sizes, default=0)} / median {int(statistics.median(sizes)) if sizes else 0} / max {max(sizes, default=0)})")
        for note in notes:
            print("  note: " + note)
        all_records.extend(records)

    ids = [r["recordId"] for r in all_records]
    duplicates = (set(ids) & existing_ids) | {i for i, n in Counter(ids).items() if n > 1}
    if duplicates:
        sys.exit("These recordIds already exist (use --id-prefix to make them unique): " + ", ".join(sorted(duplicates)[:10]))

    if args.dry_run:
        for record in all_records[: args.preview]:
            print(f"\n[{record['recordId']}] week {record['weekNumber']} | {record['source']}")
            print("  " + record["content"][:300].replace("\n", "\n  ") + ("..." if len(record["content"]) > 300 else ""))
        print(f"\nDry run: {len(all_records)} chunks, nothing written. Review them, then run again without --dry-run.")
        return 0

    out_path.parent.mkdir(parents=True, exist_ok=True)
    mode = "a" if args.append and out_path.exists() else "w"
    with out_path.open(mode, encoding="utf-8", newline="\n") as handle:
        for record in all_records:
            handle.write(json.dumps(record, ensure_ascii=False) + "\n")

    total = len(existing_ids) + len(all_records)
    print(f"\nWrote {len(all_records)} chunks to {out_path} ({total} records in the file).")
    print("Review the chunks against your source files, then run: validate " + str(out_path))
    return 0


# =============================================================================================
# Validation
# =============================================================================================
def validate_corpus(paths: list, min_records: int, strict: bool):
    errors: list[str] = []
    warnings: list[str] = []
    seen_ids: dict[str, str] = {}
    seen_content: dict[str, str] = {}
    valid: list[dict] = []
    many = len(paths) > 1

    for path in paths:
        rows, parse_errors = load_jsonl(path)
        errors.extend((f"{path.name}: " if many else "") + e for e in parse_errors)

        for number, row in rows:
            where = f"{path.name} line {number}" if many else f"line {number}"
            label = f"{where} ({row.get('recordId', '?')})"
            missing = [f for f in REQUIRED_FIELDS if f not in row]
            if missing:
                errors.append(f"{label}: missing field(s): {', '.join(missing)}")
                continue

            def text_field(name: str, limit: int) -> None:
                value = row[name]
                if not isinstance(value, str) or not value.strip():
                    errors.append(f"{label}: {name} is required and must be non-empty text")
                elif len(value) > limit:
                    errors.append(f"{label}: {name} is {len(value)} characters; the limit is {limit}")

            text_field("recordId", MAX_RECORD_ID)
            text_field("courseCode", MAX_COURSE)
            text_field("sourceTitle", MAX_TITLE)
            text_field("category", MAX_CATEGORY)
            text_field("source", MAX_SOURCE)
            text_field("content", MAX_CONTENT)

            week = row["weekNumber"]
            if isinstance(week, bool) or not isinstance(week, int) or not (MIN_WEEK <= week <= MAX_WEEK):
                errors.append(f"{label}: weekNumber must be an integer {MIN_WEEK}-{MAX_WEEK} (use 0 when the source has no week)")

            content = row["content"] if isinstance(row["content"], str) else ""
            record_id = row["recordId"] if isinstance(row["recordId"], str) else ""
            if PLACEHOLDER_MARKER in content.lower():
                errors.append(f"{label}: this is the template placeholder, not real course evidence")
            if record_id in seen_ids:
                errors.append(f"{label}: duplicate recordId (first seen at {seen_ids[record_id]})")
            elif record_id:
                seen_ids[record_id] = where

            fingerprint = hashlib.sha1(re.sub(r"\s+", " ", content.lower()).strip().encode("utf-8")).hexdigest()
            if content and fingerprint in seen_content:
                warnings.append(f"{label}: content duplicates {seen_content[fingerprint]}")
            elif content:
                seen_content[fingerprint] = record_id

            if content and len(content) < WARN_SHORT:
                warnings.append(f"{label}: very short chunk ({len(content)} chars); it may be a heading or a split artefact")
            if len(content) > WARN_LONG:
                warnings.append(f"{label}: long chunk ({len(content)} chars); long chunks dilute retrieval and may exceed the embedding context")
            if isinstance(row.get("source"), str) and len(row["source"].strip()) < 8:
                warnings.append(f"{label}: source is too vague to cite")
            valid.append(row)

    for path in paths:
        print(f"Corpus file: {path}")
    print(f"Records: {len(valid)}   (target {min_records}+)")
    if valid:
        by_course = Counter(r["courseCode"] for r in valid)
        by_category = Counter(r["category"] for r in valid)
        by_week = Counter(r["weekNumber"] for r in valid if isinstance(r["weekNumber"], int))
        sizes = [len(r["content"]) for r in valid if isinstance(r["content"], str)]
        print("By course:   " + ", ".join(f"{k}: {v}" for k, v in sorted(by_course.items())))
        print("By category: " + ", ".join(f"{k}: {v}" for k, v in sorted(by_category.items())))
        print("By week:     " + ", ".join(f"{k}: {v}" for k, v in sorted(by_week.items())))
        if sizes:
            print(f"Chunk size (chars): min {min(sizes)} / median {int(statistics.median(sizes))} / max {max(sizes)}")

    if len(valid) < min_records:
        message = f"corpus has {len(valid)} records; the project target is {min_records}+ ({min_records - len(valid)} to go)"
        (errors if strict else warnings).append(message)
    return valid, errors, warnings


def validate_queries(path: Path, corpus_ids: set[str]) -> tuple[list[str], list[str]]:
    errors: list[str] = []
    warnings: list[str] = []
    rows, parse_errors = load_jsonl(path)
    errors.extend(parse_errors)

    ids: set[str] = set()
    referenced: set[str] = set()
    answerable = negatives = 0
    for number, row in rows:
        label = f"query line {number} ({row.get('id', '?')})"
        query_id = row.get("id")
        query = row.get("query")
        expected = row.get("expected") or []
        abstain = bool(row.get("shouldAbstain", False))

        if not isinstance(query_id, str) or not query_id.strip():
            errors.append(f"{label}: id is required")
        elif query_id.lower() in ids:
            errors.append(f"{label}: duplicate id")
        else:
            ids.add(query_id.lower())
        if not isinstance(query, str) or not query.strip() or len(query) > 4000:
            errors.append(f"{label}: query is required and must be at most 4000 characters")
        if not isinstance(expected, list) or not all(isinstance(e, str) for e in expected):
            errors.append(f"{label}: expected must be a list of recordId strings")
            continue

        if abstain:
            negatives += 1
            if expected:
                errors.append(f"{label}: shouldAbstain queries must not list expected records")
        else:
            answerable += 1
            if not expected:
                errors.append(f"{label}: answerable query needs at least one expected recordId (or set shouldAbstain)")
        for record_id in expected:
            if record_id not in corpus_ids:
                errors.append(f"{label}: expected record '{record_id}' is not in the corpus")
            referenced.add(record_id)

    print(f"\nBenchmark queries: {path}")
    print(f"Queries: {answerable} answerable, {negatives} should-abstain")
    if corpus_ids:
        covered = len(referenced & corpus_ids)
        print(f"Corpus records referenced by at least one query: {covered} of {len(corpus_ids)}")
        if answerable and covered < len(corpus_ids) / 2:
            warnings.append("fewer than half of the corpus records are referenced by any query; add questions so the benchmark covers more of the corpus")
    if answerable < 20:
        warnings.append(f"only {answerable} answerable queries; aim for 20+ with varied wording for a meaningful benchmark")
    if negatives < 5:
        warnings.append(f"only {negatives} should-abstain queries; aim for 5+ including near-topic ones the corpus does not cover")
    return errors, warnings


def command_validate(args) -> int:
    paths = [Path(name) for name in args.corpus]
    for path in paths:
        if not path.is_file():
            sys.exit(f"File not found: {path}")
    valid, errors, warnings = validate_corpus(paths, args.min_records, args.strict)

    if args.queries:
        query_path = Path(args.queries)
        if not query_path.is_file():
            sys.exit(f"File not found: {query_path}")
        corpus_ids = {r["recordId"] for r in valid if isinstance(r.get("recordId"), str)}
        q_errors, q_warnings = validate_queries(query_path, corpus_ids)
        errors.extend(q_errors)
        warnings.extend(q_warnings)

    limit = args.show
    if warnings:
        print(f"\nWarnings ({len(warnings)}):")
        for item in warnings[:limit]:
            print("  - " + item)
        if len(warnings) > limit:
            print(f"  ... and {len(warnings) - limit} more (use --show N to see more)")
    if errors:
        print(f"\nERRORS ({len(errors)}):")
        for item in errors[:limit]:
            print("  - " + item)
        if len(errors) > limit:
            print(f"  ... and {len(errors) - limit} more (use --show N to see more)")
        print("\nFAILED: fix the errors above before running --ingest.")
        return 1
    print("\nOK: no errors." + (" Review the warnings above." if warnings else ""))
    return 0


# =============================================================================================
def main() -> int:
    parser = argparse.ArgumentParser(description="Course corpus tool: chunk course files into JSONL and validate the result.")
    sub = parser.add_subparsers(dest="command", required=True)

    chunk = sub.add_parser("chunk", help="chunk .md/.txt/.docx/.pdf/.pptx files into JSONL records")
    chunk.add_argument("inputs", nargs="+", help="source files to chunk")
    chunk.add_argument("--course", required=True, help="course code, e.g. COMP212")
    chunk.add_argument("--category", default="Lecture", help="e.g. Lecture, Lab, Assessment, Course Outline (default: Lecture)")
    chunk.add_argument("--week", type=int, help="week number (0 = none). Default: detected from the file name, e.g. week06_linq.pdf")
    chunk.add_argument("--title", help="source title (one input file only). Default: the file name")
    chunk.add_argument("--id-prefix", help="recordId prefix. Default: COURSE-Wnn-FILENAME")
    chunk.add_argument("--out", default="data/course-chunks.jsonl", help="output JSONL (default: data/course-chunks.jsonl)")
    chunk.add_argument("--append", action="store_true", help="add to an existing output file")
    chunk.add_argument("--overwrite", action="store_true", help="replace an existing output file")
    chunk.add_argument("--max-chars", type=int, default=DEFAULT_MAX_CHARS, help=f"max characters per chunk (default {DEFAULT_MAX_CHARS})")
    chunk.add_argument("--min-chars", type=int, default=DEFAULT_MIN_CHARS, help=f"merge trailing pieces shorter than this (default {DEFAULT_MIN_CHARS})")
    chunk.add_argument("--overlap", type=int, default=0, help="characters of the previous chunk to repeat (sliding window, default 0)")
    chunk.add_argument("--per-page", action="store_true", help="PDF documents: start a new chunk on every page instead of packing pages together")
    chunk.add_argument("--slides", action="store_true", help="treat a PDF as a slide deck (automatic for .pptx): clean bullets/footers, pack neighbouring slides, skip picture-only slides")
    chunk.add_argument("--strip", action="append", default=[], metavar="REGEX", help="slide decks: drop lines matching this regex (repeatable), e.g. an instructor name or a copyright line")
    chunk.add_argument("--source-name", help="file name to show in the 'source' citation (one input file only). Default: the real file name")
    chunk.add_argument("--dry-run", action="store_true", help="show the chunks without writing a file")
    chunk.add_argument("--preview", type=int, default=5, help="chunks to print in --dry-run (default 5)")
    chunk.set_defaults(func=command_chunk)

    validate = sub.add_parser("validate", help="validate one or more JSONL corpus files and optionally a benchmark query file")
    validate.add_argument("corpus", nargs="+", help="corpus JSONL file(s) to check together")
    validate.add_argument("--queries", help="benchmark queries JSONL to cross-check against the corpus")
    validate.add_argument("--min-records", type=int, default=TARGET_RECORDS, help=f"target record count (default {TARGET_RECORDS})")
    validate.add_argument("--strict", action="store_true", help="treat being below --min-records as an error")
    validate.add_argument("--show", type=int, default=25, help="max warnings/errors to print (default 25)")
    validate.set_defaults(func=command_validate)

    args = parser.parse_args()
    if getattr(args, "max_chars", DEFAULT_MAX_CHARS) < 200:
        parser.error("--max-chars must be at least 200")
    if getattr(args, "overlap", 0) < 0 or getattr(args, "overlap", 0) > getattr(args, "max_chars", DEFAULT_MAX_CHARS) // 3:
        parser.error("--overlap must be between 0 and one third of --max-chars")
    return args.func(args)


if __name__ == "__main__":
    sys.exit(main())
