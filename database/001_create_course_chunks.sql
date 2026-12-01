/*
  COMP212 Intelligent Student Academic Assistant
  Target: SQL Server 2025 (17.x) with native VECTOR / VECTOR_DISTANCE support.

  Run this script while connected to master. It creates the AcademicAssistant
  database if needed, then creates dbo.CourseChunks with VECTOR(768).
  Keep this dimension aligned with appsettings.json -> Embeddings -> Dimensions.
*/
SET NOCOUNT ON;
GO

IF DB_ID(N'AcademicAssistant') IS NULL
BEGIN
    CREATE DATABASE [AcademicAssistant];
END;
GO

USE [AcademicAssistant];
GO

IF OBJECT_ID(N'dbo.CourseChunks', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.CourseChunks
    (
        RecordId        nvarchar(128)  NOT NULL,
        CourseCode      nvarchar(32)   NOT NULL,
        SourceTitle     nvarchar(256)  NOT NULL,
        Category        nvarchar(64)   NOT NULL,
        WeekNumber      int            NOT NULL CONSTRAINT DF_CourseChunks_WeekNumber DEFAULT (0),
        Source          nvarchar(1024) NOT NULL,
        Content         nvarchar(max)  NOT NULL,
        Embedding       VECTOR(768)    NOT NULL,
        EmbeddingModel  nvarchar(128)  NOT NULL,
        CreatedAtUtc    datetime2(3)   NOT NULL CONSTRAINT DF_CourseChunks_CreatedAtUtc DEFAULT (SYSUTCDATETIME()),
        UpdatedAtUtc    datetime2(3)   NOT NULL CONSTRAINT DF_CourseChunks_UpdatedAtUtc DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT PK_CourseChunks PRIMARY KEY CLUSTERED (RecordId),
        CONSTRAINT CK_CourseChunks_WeekNumber CHECK (WeekNumber BETWEEN 0 AND 60),
        CONSTRAINT CK_CourseChunks_Content CHECK (LEN(Content) > 0)
    );

    CREATE INDEX IX_CourseChunks_Course_Week
        ON dbo.CourseChunks (CourseCode, WeekNumber)
        INCLUDE (SourceTitle, Category, EmbeddingModel);
END;
GO

/* Verify the table and native vector operations. */
DECLARE @Left VECTOR(2) = CAST('[1.0, 0.0]' AS VECTOR(2));
DECLARE @Right VECTOR(2) = CAST('[1.0, 0.0]' AS VECTOR(2));

SELECT
    DB_NAME() AS DatabaseName,
    COUNT_BIG(*) AS CourseChunkCount
FROM dbo.CourseChunks;

SELECT CAST(VECTOR_DISTANCE('cosine', @Left, @Right) AS float) AS VectorDistanceSelfTest;
GO
