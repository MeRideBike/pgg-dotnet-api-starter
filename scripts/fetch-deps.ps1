<#
.SYNOPSIS
    Downloads pinned PGG.Diagnostics.AspNetCore v0.1.0 from GitHub Releases into ./packages and verifies its SHA-256 hash.
#>
[CmdletBinding()]
param()

$ErrorActionPreference = "Stop"
$repoRoot = Split-Path -Parent $PSScriptRoot
$packagesDir = Join-Path $repoRoot "packages"
New-Item -ItemType Directory -Force -Path $packagesDir | Out-Null

$fileName = "PGG.Diagnostics.AspNetCore.0.1.0.nupkg"
$expectedSha256 = "b01eda2eb46a7c41ced99cda5fd7f916b454d145c7418a8d6597caf09f8feda9"
$url = "https://github.com/MeRideBike/pgg-diagnostics-aspnet/releases/download/v0.1.0/$fileName"
$dest = Join-Path $packagesDir $fileName

if (Test-Path -LiteralPath $dest) {
    $existing = (Get-FileHash -Algorithm SHA256 -Path $dest).Hash.ToLowerInvariant()
    if ($existing -eq $expectedSha256) {
        Write-Host "Verified existing $fileName ($existing)."
        return
    }
    Write-Warning "Existing $fileName hash mismatch ($existing); removing and re-downloading."
    Remove-Item -LiteralPath $dest -Force
}

$tmp = "$dest.$([Guid]::NewGuid().ToString('N')).tmp"
try {
    if ($PSVersionTable.PSVersion.Major -lt 7) {
        [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
    }

    $maxAttempts = 3
    for ($attempt = 1; $attempt -le $maxAttempts; $attempt++) {
        try {
            Invoke-WebRequest -Uri $url -OutFile $tmp -UseBasicParsing -TimeoutSec 60
            break
        }
        catch {
            if ($attempt -eq $maxAttempts) { throw }
            Start-Sleep -Seconds 2
        }
    }

    $actual = (Get-FileHash -Algorithm SHA256 -Path $tmp).Hash.ToLowerInvariant()
    if ($actual -ne $expectedSha256) {
        throw "SHA-256 verification failed for $fileName! Expected $expectedSha256, got $actual."
    }
    Move-Item -LiteralPath $tmp -Destination $dest -Force
    Write-Host "Downloaded and verified $fileName ($actual)."
}
finally {
    Remove-Item -LiteralPath $tmp -ErrorAction SilentlyContinue
}
