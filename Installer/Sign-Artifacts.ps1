param(
    [Parameter(Mandatory = $true)]
    [string]$TargetPath,

    [switch]$VerifyOnly
)

$ErrorActionPreference = "Stop"

function Find-SignTool {
    $cmd = Get-Command "signtool.exe" -ErrorAction SilentlyContinue
    if ($cmd) {
        return $cmd.Source
    }

    $kitsRoot = "${env:ProgramFiles(x86)}\Windows Kits\10\bin"
    if (Test-Path $kitsRoot) {
        $found = Get-ChildItem -Path $kitsRoot -Recurse -Filter "signtool.exe" -ErrorAction SilentlyContinue |
            Where-Object { $_.FullName -match "\\x64\\signtool\.exe$" } |
            Sort-Object FullName -Descending |
            Select-Object -First 1
        if ($found) {
            return $found.FullName
        }
    }

    return $null
}

function Test-SigningConfigured {
    if (-not [string]::IsNullOrWhiteSpace($env:DROPZONE_SIGN_CERT_THUMBPRINT)) {
        return $true
    }
    if (-not [string]::IsNullOrWhiteSpace($env:DROPZONE_SIGN_PFX_PATH)) {
        return $true
    }
    return $false
}

if (-not (Test-Path -LiteralPath $TargetPath)) {
    throw "Artifact to sign was not found: $TargetPath"
}

$resolvedTarget = (Resolve-Path -LiteralPath $TargetPath).Path
$signTool = Find-SignTool

if ($VerifyOnly) {
    if ($signTool) {
        & $signTool verify /pa /v "$resolvedTarget"
        if ($LASTEXITCODE -ne 0) {
            throw "signtool verification failed for $resolvedTarget"
        }
    }
    else {
        $sig = Get-AuthenticodeSignature -FilePath $resolvedTarget
        if ($sig.Status -ne [System.Management.Automation.SignatureStatus]::Valid) {
            throw "Authenticode signature invalid ($($sig.Status)) for $resolvedTarget"
        }
    }
    return
}

if (-not (Test-SigningConfigured)) {
    throw "Code signing is not configured. Set DROPZONE_SIGN_CERT_THUMBPRINT (Windows Certificate Store) or DROPZONE_SIGN_PFX_PATH (+ DROPZONE_SIGN_PFX_PASSWORD)."
}

if (-not $signTool) {
    throw "signtool.exe was not found. Install the Windows 10/11 SDK (Signing Tools for Desktop Apps) or add signtool.exe to PATH."
}

$timestampUrl = if ([string]::IsNullOrWhiteSpace($env:DROPZONE_SIGN_TIMESTAMP_URL)) {
    "http://timestamp.digicert.com"
}
else {
    $env:DROPZONE_SIGN_TIMESTAMP_URL.Trim()
}

$description = if ([string]::IsNullOrWhiteSpace($env:DROPZONE_SIGN_DESCRIPTION)) {
    "DROPZONE"
}
else {
    $env:DROPZONE_SIGN_DESCRIPTION.Trim()
}

$signArgs = @(
    "sign",
    "/fd", "SHA256",
    "/tr", $timestampUrl,
    "/td", "SHA256",
    "/d", $description
)

if (-not [string]::IsNullOrWhiteSpace($env:DROPZONE_SIGN_URL)) {
    $signArgs += @("/du", $env:DROPZONE_SIGN_URL.Trim())
}

if (-not [string]::IsNullOrWhiteSpace($env:DROPZONE_SIGN_CERT_THUMBPRINT)) {
    $thumbprint = ($env:DROPZONE_SIGN_CERT_THUMBPRINT -replace "\s+", "").ToUpperInvariant()
    $storeLocation = if ([string]::Equals($env:DROPZONE_SIGN_CERT_STORE_LOCATION, "LocalMachine", [StringComparison]::OrdinalIgnoreCase)) {
        "LocalMachine"
    }
    else {
        "CurrentUser"
    }

    $certPath = "Cert:\$storeLocation\My\$thumbprint"
    $cert = Get-Item -Path $certPath -ErrorAction SilentlyContinue
    if (-not $cert) {
        throw "Certificate with thumbprint $thumbprint was not found in $certPath."
    }
    if (-not $cert.HasPrivateKey) {
        throw "Certificate $thumbprint in $certPath does not have an associated private key."
    }

    $signArgs += @("/sha1", $thumbprint)
    if ($storeLocation -eq "LocalMachine") {
        $signArgs += "/sm"
    }
}
else {
    $pfxPath = $env:DROPZONE_SIGN_PFX_PATH
    if (-not (Test-Path -LiteralPath $pfxPath)) {
        throw "PFX file not found at DROPZONE_SIGN_PFX_PATH: $pfxPath"
    }

    $signArgs += @("/f", (Resolve-Path -LiteralPath $pfxPath).Path)
    if (-not [string]::IsNullOrEmpty($env:DROPZONE_SIGN_PFX_PASSWORD)) {
        $signArgs += @("/p", $env:DROPZONE_SIGN_PFX_PASSWORD)
    }
}

$signArgs += $resolvedTarget

Write-Host "==> Signing $(Split-Path -Leaf $resolvedTarget) with SHA-256 and RFC 3161 timestamp ($timestampUrl)..." -ForegroundColor Cyan
& $signTool @signArgs
if ($LASTEXITCODE -ne 0) {
    throw "signtool.exe failed with exit code $LASTEXITCODE for $resolvedTarget"
}

Write-Host "==> Verifying Authenticode signature for $(Split-Path -Leaf $resolvedTarget)..." -ForegroundColor Cyan
& $signTool verify /pa /v "$resolvedTarget"
if ($LASTEXITCODE -ne 0) {
    throw "Signature verification failed for $resolvedTarget"
}
