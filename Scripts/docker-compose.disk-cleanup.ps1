# Opt-in disk cleanup for this repository's docker compose project.
#
# The project name is this directory's name, lowercased, with every
# character outside [a-z0-9_-] removed. It must start with a letter or
# digit. That is the name compose uses when nothing overrides it. Every
# compose command passes it with -p and this repository's compose file
# with -f. The script does not ask compose which name to use: compose
# would also read COMPOSE_PROJECT_NAME from the process environment and
# from the .env file next to docker-compose.yml. Unsetting the process
# variable does not stop the .env value from being used.
#
# When the process environment or that .env file names a different
# project, the script prints each name and where it came from. An
# interactive run asks which one to clean and aborts if you press Enter.
# A non-interactive run stops unless -ProjectName is one of those names.
# A name that matches none of them is refused.
#
# Always, for that one project:
#   docker compose down -v --remove-orphans
#   docker image prune of dangling images labeled for the project
#
# Only with -PruneBuildCache, or after an interactive yes:
#   docker builder prune --keep-storage 10GB
# The build cache is shared by every project on this Docker daemon.
#
# Does not run docker system prune, docker volume prune, or docker image prune -a.
# Does not remove named images, and does not remove the Aspire AppHost volumes
# (link-aspire-*). Those are reset with the command in DotNet/Link.AspireAppHost/README.md.
#
# Usage, from anywhere:
#   ./Scripts/docker-compose.disk-cleanup.ps1
#   ./Scripts/docker-compose.disk-cleanup.ps1 -PruneBuildCache
#   ./Scripts/docker-compose.disk-cleanup.ps1 -SkipBuildCache
#   ./Scripts/docker-compose.disk-cleanup.ps1 -ProjectName <name>
#
[CmdletBinding()]
param(
    [switch]$PruneBuildCache,
    [switch]$SkipBuildCache,
    [string]$ProjectName
)

$ErrorActionPreference = 'Continue'

if ($PruneBuildCache -and $SkipBuildCache) {
    Write-Error 'Pass only one of -PruneBuildCache and -SkipBuildCache.'
    exit 2
}

$Root = Split-Path -Parent $PSScriptRoot
$ComposeFile = Join-Path $Root 'docker-compose.yml'
if (-not (Test-Path -LiteralPath $ComposeFile)) {
    Write-Error "docker-compose.yml was not found at $ComposeFile."
    exit 1
}

Set-Location -LiteralPath $Root

function Test-ComposeProjectName([string]$Name) {
    if ([string]::IsNullOrEmpty($Name)) {
        return $false
    }

    return $Name -cmatch '^[a-z0-9][a-z0-9_-]*$'
}

function Get-DirectoryProjectName([string]$DirectoryPath) {
    $base = [System.IO.Path]::GetFileName($DirectoryPath.TrimEnd('\', '/'))
    if ([string]::IsNullOrEmpty($base)) {
        return $null
    }

    # Same rule compose uses for the directory default.
    $normalized = [regex]::Replace($base.ToLowerInvariant(), '[^a-z0-9_-]', '')
    if (Test-ComposeProjectName $normalized) {
        return $normalized
    }

    return $null
}

function Convert-DotEnvRawValue([string]$Raw) {
    if ($Raw.Length -ge 1 -and $Raw[0] -eq '"') {
        $builder = New-Object System.Text.StringBuilder
        for ($i = 1; $i -lt $Raw.Length; $i++) {
            $char = $Raw[$i]
            if ($char -eq '\') {
                if ($i + 1 -ge $Raw.Length) {
                    break
                }

                $next = $Raw[$i + 1]
                switch ($next) {
                    'n' { [void]$builder.Append("`n") }
                    'r' { [void]$builder.Append("`r") }
                    't' { [void]$builder.Append("`t") }
                    '"' { [void]$builder.Append('"') }
                    '\' { [void]$builder.Append('\') }
                    default { [void]$builder.Append($next) }
                }

                $i++
                continue
            }

            if ($char -eq '"') {
                return $builder.ToString()
            }

            [void]$builder.Append($char)
        }

        return $builder.ToString()
    }

    if ($Raw.Length -ge 1 -and $Raw[0] -eq "'") {
        $end = $Raw.IndexOf("'", 1)
        if ($end -lt 0) {
            return $Raw.Substring(1)
        }

        return $Raw.Substring(1, $end - 1)
    }

    $unquoted = $Raw.Trim()
    $comment = [regex]::Match($unquoted, '\s+#')
    if ($comment.Success) {
        $unquoted = $unquoted.Substring(0, $comment.Index).TrimEnd()
    }

    return $unquoted
}

function Read-DotEnvValue([string]$Path, [string]$Key) {
    $found = $false
    $value = ''
    if (-not (Test-Path -LiteralPath $Path)) {
        return [pscustomobject]@{ Found = $false; Value = '' }
    }

    $lines = [System.IO.File]::ReadAllLines($Path)
    for ($index = 0; $index -lt $lines.Length; $index++) {
        $text = $lines[$index].TrimEnd("`r")
        if ($index -eq 0) {
            $text = $text.TrimStart([char]0xFEFF)
        }

        $trimmed = $text.TrimStart()
        if ($trimmed.Length -eq 0 -or $trimmed.StartsWith('#')) {
            continue
        }

        if ($trimmed.Length -gt 6 -and $trimmed.Substring(0, 6) -ceq 'export' -and [char]::IsWhiteSpace($trimmed[6])) {
            $trimmed = $trimmed.Substring(6).TrimStart()
        }

        $equals = $trimmed.IndexOf('=')
        if ($equals -lt 1) {
            continue
        }

        $name = $trimmed.Substring(0, $equals).Trim()
        if ($name -cne $Key) {
            continue
        }

        $raw = $trimmed.Substring($equals + 1).TrimStart()
        $found = $true
        $value = Convert-DotEnvRawValue $raw
    }

    return [pscustomobject]@{ Found = $found; Value = $value }
}

function Get-ProcessProjectName {
    $raw = [Environment]::GetEnvironmentVariable('COMPOSE_PROJECT_NAME')
    if ($null -eq $raw) {
        return $null
    }

    $trimmed = $raw.Trim()
    if ($trimmed.Length -eq 0) {
        return $null
    }

    return $trimmed
}

# Plain function on purpose. An advanced function binds -v to -Verbose and drops it,
# so `down -v` would not remove volumes.
function Invoke-RepoCompose {
    & docker compose -f $ComposeFile -p $project @args
}

$sources = New-Object System.Collections.Generic.List[object]
$usable = New-Object System.Collections.Generic.List[string]

function Add-ProjectSource([string]$Origin, [string]$Value) {
    $valid = Test-ComposeProjectName $Value
    $sources.Add([pscustomobject]@{
            Origin = $Origin
            Value  = $Value
            Valid  = [bool]$valid
        })
    if ($valid -and -not $usable.Contains($Value)) {
        $usable.Add($Value)
    }
}

function Show-ProjectSources([string]$Heading) {
    Write-Host $Heading
    foreach ($source in $sources) {
        $shown = $source.Value
        if ([string]::IsNullOrEmpty($shown)) {
            $shown = '(empty)'
        }

        $note = ''
        if (-not $source.Valid) {
            $note = ' (not a valid project name)'
        }

        Write-Host "  $($source.Origin): $shown$note"
    }
}

$directoryName = Get-DirectoryProjectName $Root
if ($null -eq $directoryName) {
    $directoryName = ''
}

Add-ProjectSource "directory $Root" $directoryName

$environmentName = Get-ProcessProjectName
if ($null -ne $environmentName) {
    Add-ProjectSource 'process environment COMPOSE_PROJECT_NAME' $environmentName
}

$envFile = Join-Path $Root '.env'
$dotenv = Read-DotEnvValue $envFile 'COMPOSE_PROJECT_NAME'
if ($dotenv.Found) {
    Add-ProjectSource "$envFile COMPOSE_PROJECT_NAME" ([string]$dotenv.Value)
}

$disagree = -not (Test-ComposeProjectName $directoryName)
foreach ($source in $sources) {
    if ($source.Origin.StartsWith('directory ')) {
        continue
    }

    if (-not $source.Valid -or $source.Value -cne $directoryName) {
        $disagree = $true
    }
}

$explicit = $PSBoundParameters.ContainsKey('ProjectName')
if ($explicit) {
    if (-not (Test-ComposeProjectName $ProjectName)) {
        Show-ProjectSources 'Compose project names this cleanup found:'
        Write-Error "-ProjectName '$ProjectName' is not a valid compose project name."
        exit 2
    }

    $matched = $false
    foreach ($source in $sources) {
        if ($source.Valid -and $source.Value -ceq $ProjectName) {
            $matched = $true
            break
        }
    }

    if (-not $matched) {
        Show-ProjectSources 'Compose project names this cleanup found:'
        Write-Error "-ProjectName '$ProjectName' does not match a project name this cleanup found."
        exit 2
    }

    $project = $ProjectName
}
elseif (-not $disagree) {
    if (-not (Test-ComposeProjectName $directoryName)) {
        Write-Error 'Could not read this compose project name. Refusing to prune images without it.'
        exit 1
    }

    $project = $directoryName
}
else {
    Show-ProjectSources 'Compose project names do not agree.'
    $interactive = -not [Console]::IsInputRedirected
    if ($usable.Count -eq 0) {
        Write-Error 'No valid compose project name was found. Refusing to prune images.'
        exit 1
    }

    if ($interactive) {
        Write-Host ''
        Write-Host 'Which project should be cleaned?'
        for ($i = 0; $i -lt $usable.Count; $i++) {
            Write-Host ("  [{0}] {1}" -f ($i + 1), $usable[$i])
        }

        Write-Host 'Press Enter to abort.'
        $answer = Read-Host 'Project to clean'
        if ([string]::IsNullOrWhiteSpace($answer)) {
            Write-Error 'Aborted. No project was cleaned.'
            exit 1
        }

        $answer = $answer.Trim()
        $picked = $null
        foreach ($name in $usable) {
            if ($name -ceq $answer) {
                $picked = $name
                break
            }
        }

        if (-not $picked -and $answer -cmatch '^[0-9]+$') {
            $index = [int]$answer
            if ($index -ge 1 -and $index -le $usable.Count) {
                $picked = $usable[$index - 1]
            }
        }

        if (-not $picked) {
            Write-Error "'$answer' is not one of the project names above."
            exit 2
        }

        $project = $picked
    }
    else {
        Write-Host ("Pass -ProjectName set to one of: " + ($usable -join ', '))
        Write-Error 'This cleanup stopped because the compose project names do not agree.'
        exit 1
    }
}

& docker info --format '{{.ServerVersion}}' | Out-Null
if ($LASTEXITCODE -ne 0) {
    Write-Error 'Docker is not running. Start Docker Desktop, then run this script again.'
    exit 1
}

Write-Host "Compose project: $project"
Write-Host "Compose file: $ComposeFile"
Write-Host ''
Write-Host 'Containers:'
Invoke-RepoCompose ps --all
Write-Host ''
Write-Host 'Volumes labeled for this project:'
& docker volume ls --filter "label=com.docker.compose.project=$project"

Write-Host ''
Write-Host "docker compose -f $ComposeFile -p $project down -v --remove-orphans"
Invoke-RepoCompose down -v --remove-orphans
if ($LASTEXITCODE -ne 0) {
    Write-Error "docker compose down failed with exit code $LASTEXITCODE. Image and build-cache prune were not run."
    exit $LASTEXITCODE
}

Write-Host ''
Write-Host "docker image prune --force --filter dangling=true --filter label=com.docker.compose.project=$project"
& docker image prune --force --filter 'dangling=true' --filter "label=com.docker.compose.project=$project"
if ($LASTEXITCODE -ne 0) {
    Write-Error "docker image prune failed with exit code $LASTEXITCODE. Build-cache prune was not run."
    exit $LASTEXITCODE
}

$pruneCache = $false
if ($PruneBuildCache) {
    $pruneCache = $true
}
elseif (-not $SkipBuildCache) {
    $interactive = -not [Console]::IsInputRedirected
    if ($interactive) {
        Write-Host ''
        Write-Host 'The Docker build cache is shared by every project on this daemon.'
        $answer = Read-Host 'Prune it down to 10GB? [y/N]'
        if ($answer -match '^(y|yes)$') {
            $pruneCache = $true
        }
        else {
            Write-Host 'Leaving the build cache in place.'
        }
    }
    else {
        Write-Host 'Build cache left in place. Re-run with -PruneBuildCache to prune it to 10GB.'
    }
}

if ($pruneCache) {
    Write-Host ''
    Write-Host 'docker builder prune --force --keep-storage 10GB'
    & docker builder prune --force --keep-storage 10GB
    if ($LASTEXITCODE -ne 0) {
        Write-Error "docker builder prune failed with exit code $LASTEXITCODE."
        exit $LASTEXITCODE
    }
}

Write-Host ''
Write-Host 'Cleanup finished. Named images and other projects were left in place.'
exit 0
