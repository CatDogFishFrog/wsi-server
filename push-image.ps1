param(
    [string]$Server = 'main@homeserver',
    [string]$LocalContext = 'desktop-linux'
)

$ErrorActionPreference = 'Stop'
$remote = "ssh://$Server"
$archive = Join-Path ([System.IO.Path]::GetTempPath()) "wsi-server-$([guid]::NewGuid()).tar"

function Invoke-Docker {
    & docker @args
    if ($LASTEXITCODE -ne 0) {
        throw "Docker command failed (exit ${LASTEXITCODE}): $($args -join ' ')"
    }
}

Push-Location -LiteralPath $PSScriptRoot
try {
    $project = 'src/Wsi.Api/Wsi.Api.csproj'
    $versionOutput = & dotnet msbuild $project -nologo -p:Configuration=Release -getProperty:Version
    if ($LASTEXITCODE -ne 0) {
        throw 'Could not read the API project version.'
    }

    $version = ($versionOutput -join "`n").Trim()
    if ($version -cnotmatch '\A[A-Za-z0-9_][A-Za-z0-9_.-]{0,127}\z') {
        throw "Project version is not a valid Docker tag: '$version'"
    }

    $image = "wsi-server:$version"

    Invoke-Docker --host $remote info --format '{{.Name}}'
    Invoke-Docker --context $LocalContext buildx build --platform linux/amd64 --load --tag $image .
    Invoke-Docker --context $LocalContext image save --output $archive $image
    $elapsed = [System.Diagnostics.Stopwatch]::StartNew()
    $loadJob = Start-Job -ArgumentList $remote, $archive -ScriptBlock {
        param($dockerHost, $inputArchive)
        $ErrorActionPreference = 'Stop'
        $PSNativeCommandUseErrorActionPreference = $false
        & docker --host $dockerHost image load --input $inputArchive
        if ($LASTEXITCODE -ne 0) {
            throw "Docker image load failed (exit ${LASTEXITCODE})."
        }
    }
    try {
        while (-not (Wait-Job -Job $loadJob -Timeout 10)) {
            Write-Host ("Still uploading $image to ${Server} ({0:hh\:mm\:ss} elapsed)..." -f $elapsed.Elapsed)
        }
        Receive-Job -Job $loadJob
        if ($loadJob.State -ne 'Completed') {
            throw "Docker image load job ended in state $($loadJob.State)."
        }
    }
    finally {
        Remove-Job -Job $loadJob -Force
    }
    Invoke-Docker --host $remote image inspect $image --format '{{.Id}} {{.Os}}/{{.Architecture}}'

    Write-Host "Uploaded $image to $Server. Running containers were not restarted."
}
finally {
    Remove-Item -LiteralPath $archive -ErrorAction SilentlyContinue
    Pop-Location
}