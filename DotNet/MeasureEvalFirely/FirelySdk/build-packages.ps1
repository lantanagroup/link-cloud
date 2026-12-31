<#
.SYNOPSIS
    Builds the patched Firely CQL SDK packages that MeasureEvalFirely uses.
.DESCRIPTION
    Downloads the released Firely source, applies the patch beside this script and packs it as
    2.20.1-link.2. See README.md for what the patch fixes and when to stop using it.
.PARAMETER OutputDirectory
    Where the packages go. The default is git-ignored.
.PARAMETER WorkDirectory
    Where the source is downloaded and built. Must not exist yet.
#>
param(
    [string]$OutputDirectory = (Join-Path $PSScriptRoot 'packages'),
    [string]$WorkDirectory = (Join-Path ([IO.Path]::GetTempPath()) "firely-cql-$([Guid]::NewGuid().ToString('N').Substring(0, 8))")
)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true

if (Test-Path $WorkDirectory) { throw "$WorkDirectory already exists." }
New-Item -ItemType Directory -Force $OutputDirectory | Out-Null
$output = (Resolve-Path $OutputDirectory).Path

git clone --quiet --depth 1 --branch v2.20.0 -c advice.detachedHead=false https://github.com/FirelyTeam/firely-cql-sdk.git $WorkDirectory
Push-Location $WorkDirectory
try {
    # The patch may have been checked out with either line ending.
    git apply --ignore-whitespace (Join-Path $PSScriptRoot 'firely-cql-sdk-2.20.0.patch')

    $options = '-c', 'Release', '-v', 'quiet', '--nologo', '-p:CqlToolingEnabled=false', '-p:ElmToolingEnabled=false', '-p:VersionPrefix=2.20.1', '-p:VersionSuffix=link.2'
    foreach ($project in 'Iso8601', 'Elm', 'Cql.Abstractions', 'Cql.Model', 'Cql.Runtime', 'Cql', 'Cql.Firely', 'Cql.Compiler', 'Cql.Grammar', 'Cql.CqlToElm', 'CodeGeneration.NET', 'Cql.Invocation', 'Cql.Packaging') {
        dotnet pack "Cql/$project/$project.csproj" @options "-p:PackageOutputPath=$output"
    }
}
finally { Pop-Location }
Get-ChildItem $output -Filter '*2.20.1-link.2.nupkg' | Select-Object -ExpandProperty Name
