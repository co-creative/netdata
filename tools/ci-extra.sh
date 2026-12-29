#!/usr/bin/env bash
# Runs the code fixes as a user does: dotnet format, with the packed package, on a project written for 7.x.
# The unit tests do not see a code fix assembly that is missing from the package or that dotnet format cannot load.
set -euo pipefail
cd "$(dirname "$0")/.."

work=$(mktemp -d)
# a version of its own: 8.x can be in the package cache, from nuget.org
version="0.0.0-ci.$(date +%s)"
cache=$(dotnet nuget locals global-packages --list | sed 's/^global-packages: //' | tr '\\' '/' | tr -d '\r')
trap 'rm -rf "$work" "${cache%/}/net.code.adonet/$version"' EXIT

dotnet pack Net.Code.ADONet/Net.Code.ADONet.csproj -c Release --no-build -o "$work/feed" \
  -p:PackageVersion="$version" -p:EnablePackageValidation=false > /dev/null

mkdir "$work/app"
cd "$work/app"
cat > nuget.config <<EOF
<configuration>
  <packageSources><clear /><add key="feed" value="../feed" /><add key="nuget.org" value="https://api.nuget.org/v3/index.json" /></packageSources>
</configuration>
EOF
cat > app.csproj <<EOF
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Library</OutputType></PropertyGroup>
  <ItemGroup><PackageReference Include="Net.Code.ADONet" Version="$version" /></ItemGroup>
</Project>
EOF
cat > Types.cs <<'EOF'
namespace App.Data;

public record Person(int Id, string Name);

public class Outer
{
    public struct Point { public int X { get; set; } }
}
EOF
cat > Queries.cs <<'EOF'
using App.Data;
using Net.Code.ADONet;

public static class Queries
{
    public static object A(IDb db) => db.Sql("SELECT Id, Name FROM Person").AsEnumerable<Person>();
    public static object B(IDb db) => db.Sql("SELECT Id, Name FROM Person").Single<Person>();
    public static object C(IDb db) => db.Sql("SELECT X FROM Point").AsEnumerable<Outer.Point>();
}
EOF

if dotnet build > build.log 2>&1; then echo "The 7.x project should not compile."; exit 1; fi
dotnet format analyzers --no-restore --diagnostics CS0311 CS0315
cat Types.cs
dotnet build --no-restore -warnaserror
