; Unshipped analyzer release
; https://github.com/dotnet/roslyn-analyzers/blob/main/src/Microsoft.CodeAnalysis.Analyzers/ReleaseTrackingAnalyzers.Help.md

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
ADONET001 | Net.Code.ADONet | Error | MappingGenerator: unsupported property type
ADONET002 | Net.Code.ADONet | Warning | MappingGenerator: type or containing type is not partial
ADONET003 | Net.Code.ADONet.Sql | Warning | SqlLiteralAnalyzer: SQL parameter is not supplied
ADONET004 | Net.Code.ADONet.Sql | Warning | SqlLiteralAnalyzer: supplied parameter is not used in the SQL
ADONET005 | Net.Code.ADONet.Sql | Warning | SqlLiteralAnalyzer: mapped column is not in the SELECT list
ADONET006 | Net.Code.ADONet | Error | MappingGenerator: record cannot be created through its constructor
ADONET007 | Net.Code.ADONet.Sql | Warning | SqlLiteralAnalyzer: SQL returns fewer result sets than are read
ADONET008 | Net.Code.ADONet | Warning | KeyAnalyzer: key does not match the key of the type
