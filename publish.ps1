$ErrorActionPreference = 'Stop'
$scriptPath = Join-Path $PSScriptRoot 'packaging/publish.py'
if (Get-Command py -ErrorAction SilentlyContinue) {
    & py -3 $scriptPath @args
} else {
    & python $scriptPath @args
}
if ($LASTEXITCODE -ne 0) { throw "Portable build failed (exit code $LASTEXITCODE)." }
