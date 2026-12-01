USE [AcademicAssistant];
GO

DECLARE @Left VECTOR(3) = CAST('[1.0, 0.0, 0.0]' AS VECTOR(3));
DECLARE @Right VECTOR(3) = CAST('[0.0, 1.0, 0.0]' AS VECTOR(3));

SELECT
    CAST(SERVERPROPERTY('ProductVersion') AS nvarchar(128)) AS ProductVersion,
    CAST(SERVERPROPERTY('ProductMajorVersion') AS int) AS ProductMajorVersion,
    CAST(VECTOR_DISTANCE('cosine', @Left, @Right) AS float) AS CosineDistanceSelfTest;

SELECT
    c.name AS EmbeddingColumn,
    TYPE_NAME(c.user_type_id) AS SqlType,
    c.vector_dimensions AS VectorDimensions,
    c.vector_base_type_desc AS VectorBaseType
FROM sys.columns AS c
WHERE c.object_id = OBJECT_ID(N'dbo.CourseChunks') AND c.name = N'Embedding';

SELECT
    COUNT_BIG(*) AS TotalCourseChunks,
    COUNT(DISTINCT CourseCode) AS DistinctCourses,
    COUNT(DISTINCT EmbeddingModel) AS DistinctEmbeddingModels
FROM dbo.CourseChunks;

SELECT EmbeddingModel, COUNT_BIG(*) AS Records
FROM dbo.CourseChunks
GROUP BY EmbeddingModel
ORDER BY Records DESC;
GO
