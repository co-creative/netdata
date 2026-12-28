#requires -Version 7
<#
.SYNOPSIS
    Starts and stops the databases of Net.Code.ADONet.Tests.Integration in containers.
.DESCRIPTION
    The images, ports and passwords are those of .github/workflows/integration.yml and Config.cs. The databases are
    throwaway: they keep no data after 'down'. SQLite runs in memory and needs no container.
.PARAMETER Command
    up      create the containers that do not run yet, in parallel, and wait until they accept queries (default)
    down    remove the containers
    status  show which databases accept queries
.PARAMETER Database
    Only these databases. Default: all.
.PARAMETER Engine
    wslc (WSL 2.9.3 or later), podman or docker. Default: the first one that is installed.
.EXAMPLE
    ./tools/databases.ps1 up
.EXAMPLE
    ./tools/databases.ps1 up -Database Oracle, MySql -Engine podman
#>
param(
    [ValidateSet('up', 'down', 'status')] [string] $Command = 'up',
    [ValidateSet('SqlServer', 'PostgreSql', 'MySql', 'Oracle', 'DB2')] [string[]] $Database = @('SqlServer', 'PostgreSql', 'MySql', 'Oracle', 'DB2'),
    [ValidateSet('wslc', 'podman', 'docker')] [string] $Engine,
    [int] $TimeoutSeconds = 600
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false

if (-not $Engine) {
    $Engine = 'wslc', 'podman', 'docker' | Where-Object { Get-Command $_ -ErrorAction SilentlyContinue } | Select-Object -First 1
    if (-not $Engine) { throw 'No container engine found: run "wsl --update" for wslc, or install Podman or Docker.' }
}

# Ready is run inside the container; it must log in, because a server listens before it accepts queries.
$definitions = @{
    SqlServer  = @{
        Image = 'mcr.microsoft.com/mssql/server:2022-latest'; Port = 1433
        Environment = 'ACCEPT_EULA=Y', 'MSSQL_SA_PASSWORD=P#ssword1!', 'MSSQL_PID=Express'
        Ready = '/opt/mssql-tools18/bin/sqlcmd', '-S', 'localhost', '-U', 'sa', '-P', 'P#ssword1!', '-C', '-b', '-Q', 'SELECT 1'
    }
    PostgreSql = @{
        Image = 'docker.io/library/postgres:17'; Port = 5432
        Environment = , 'POSTGRES_PASSWORD=P#ssword1!'
        # over TCP: the temporary server of the first start only listens on a socket
        Ready = 'pg_isready', '-h', '127.0.0.1', '-U', 'postgres'
    }
    MySql      = @{
        Image = 'docker.io/library/mysql:8.4'; Port = 3306
        Environment = , 'MYSQL_ROOT_PASSWORD=root'
        Ready = 'mysql', '-h', '127.0.0.1', '-uroot', '-proot', '-e', 'SELECT 1'
    }
    Oracle     = @{
        Image = 'docker.io/gvenzl/oracle-free:slim'; Port = 1521
        Environment = , 'ORACLE_PASSWORD=P#ssword1!'
        Ready = , 'healthcheck.sh'
    }
    DB2        = @{
        # the first start creates the instance and the database, which takes minutes
        Image = 'icr.io/db2_community/db2:latest'; Port = 50000
        Environment = 'LICENSE=accept', 'DB2INST1_PASSWORD=P#ssword1!', 'DBNAME=testdb', 'ARCHIVE_LOGS=false', 'AUTOCONFIG=false', 'PERSISTENT_HOME=false'
        # instead of --privileged, which wslc does not have
        Capabilities = 'IPC_LOCK', 'IPC_OWNER', 'SYS_NICE'
        Ready = 'su', '-', 'db2inst1', '-c', 'db2 connect to testdb'
    }
}

$results = $Database | Select-Object -Unique | ForEach-Object -ThrottleLimit 5 -Parallel {
    $name = $_
    $engine = $using:Engine
    $definition = ($using:definitions)[$name]
    $container = "yadal-$($name.ToLowerInvariant())"
    $ready = $definition.Ready
    $watch = [Diagnostics.Stopwatch]::StartNew()

    function Get-Result([string] $state, [string] $detail) {
        [pscustomobject]@{ Database = $name; State = $state; Port = $definition.Port; Seconds = [int]$watch.Elapsed.TotalSeconds; Detail = $detail }
    }
    function Test-Ready {
        & $engine exec $container @ready *> $null
        $LASTEXITCODE -eq 0
    }

    switch ($using:Command) {
        'status' {
            if (Test-Ready) { Get-Result 'ready' } else { Get-Result 'not available' }
        }
        'down' {
            & $engine inspect $container *> $null
            if ($LASTEXITCODE -ne 0) { Get-Result 'not present'; break }
            $output = & $engine rm --force --volumes $container 2>&1
            if ($LASTEXITCODE -eq 0) { Get-Result 'removed' } else { Get-Result 'failed' "$output" }
        }
        'up' {
            if (Test-Ready) { Get-Result 'ready' 'was already running'; break }
            & $engine inspect $container *> $null
            if ($LASTEXITCODE -eq 0) {
                $output = & $engine start $container 2>&1
            }
            else {
                $options = @('--detach', '--name', $container, '--publish', "127.0.0.1:$($definition.Port):$($definition.Port)")
                foreach ($variable in $definition.Environment) { $options += '--env', $variable }
                foreach ($capability in $definition.Capabilities) { $options += '--cap-add', $capability }
                $output = & $engine run @options $definition.Image 2>&1
            }
            if ($LASTEXITCODE -ne 0) { Get-Result 'failed' (($output | Select-Object -Last 3) -join ' '); break }
            $started = $watch.Elapsed
            while (-not (Test-Ready)) {
                if (($watch.Elapsed - $started).TotalSeconds -gt $using:TimeoutSeconds) {
                    Get-Result 'failed' "not ready in time; see: $engine logs $container"
                    return
                }
                Start-Sleep -Seconds 2
            }
            Get-Result 'ready'
        }
    }
}

Write-Host "Engine: $Engine"
$results | Sort-Object Database | Format-Table -AutoSize -Wrap | Out-Host
if ($results.State -contains 'failed' -or ($Command -eq 'status' -and $results.State -contains 'not available')) { exit 1 }
exit 0
