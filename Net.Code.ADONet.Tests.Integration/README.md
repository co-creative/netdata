# Integration tests

The integration tests run against real databases:

| Database | Driver | Locally |
|---|---|---|
| SQL Server | Microsoft.Data.SqlClient | container, or else LocalDB |
| PostgreSQL | Npgsql | container |
| MySQL | MySql.Data | container |
| Oracle | Oracle.ManagedDataAccess.Core | container |
| DB2 | Net.IBM.Data.Db2 (Linux: Net.IBM.Data.Db2-lnx) | container; the first start takes about two minutes |
| SQLite | Microsoft.Data.Sqlite and System.Data.SQLite | in memory |

## Run them

`tools/databases.ps1` (PowerShell 7) starts the same images as `.github/workflows/integration.yml`, and waits until they
accept queries:

```powershell
./tools/databases.ps1 up
dotnet test --project Net.Code.ADONet.Tests.Integration
./tools/databases.ps1 down
```

It uses the first container engine it finds: `wslc`, which is part of WSL 2.9.3 and later (`wsl --update`), Podman or
Docker. `-Engine` chooses another one, and `-Database Oracle, MySql` starts only those. `status` shows which databases
are ready. The databases keep no data after `down`.

The tests of a database that is not reachable are skipped. To make them fail instead, as CI does:

```powershell
$env:YADAL_REQUIRE_DATABASES = 'SqlServer,PostgreSql,MySql,Oracle,DB2,SqLite,MSSqlite'
```

`wslc` keeps its images on drive C by default. Run `wslc settings` and set `session.storagePath` to move them.
