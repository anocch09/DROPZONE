param(
    [switch]$SkipTests,
    [switch]$Sign,
    [switch]$RequireSigning,
    [string]$Publisher
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot

$resolvedPublisher = if (-not [string]::IsNullOrWhiteSpace($Publisher)) {
    $Publisher.Trim()
}
elseif (-not [string]::IsNullOrWhiteSpace($env:DROPZONE_PUBLISHER)) {
    $env:DROPZONE_PUBLISHER.Trim()
}
else {
    "DROPZONE"
}

$hasSigningEnv = (-not [string]::IsNullOrWhiteSpace($env:DROPZONE_SIGN_CERT_THUMBPRINT)) -or
                 (-not [string]::IsNullOrWhiteSpace($env:DROPZONE_SIGN_PFX_PATH))

$shouldSign = $Sign -or $RequireSigning -or $hasSigningEnv

if ($RequireSigning -and -not $hasSigningEnv) {
    throw "RequireSigning was specified, but neither DROPZONE_SIGN_CERT_THUMBPRINT nor DROPZONE_SIGN_PFX_PATH is configured."
}

Push-Location $root
try {
    Write-Host "==> Building Release (Publisher: $resolvedPublisher)..." -ForegroundColor Cyan
    dotnet build "DROPZONE.sln" -c Release -p:AppPublisher="$resolvedPublisher"
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    if (-not $SkipTests) {
        Write-Host "==> Running test suite..." -ForegroundColor Cyan
        dotnet test "DROPZONE.sln" -c Release --no-build
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    }

    Write-Host "==> Publishing self-contained win-x64 build..." -ForegroundColor Cyan
    dotnet publish "DROPZONE\DROPZONE.csproj" -c Release -p:PublishProfile=win-x64 -p:AppPublisher="$resolvedPublisher"
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    $publishedExe = Join-Path $root "DROPZONE\bin\Release\net10.0-windows\win-x64\publish\DROPZONE.exe"
    $signScript = Join-Path $PSScriptRoot "Sign-Artifacts.ps1"

    if ($shouldSign) {
        & $signScript -TargetPath $publishedExe
    }
    else {
        Write-Host "==> Signing skipped (no certificate env vars set). Installer will be unsigned." -ForegroundColor Yellow
    }

    $isccCmd = Get-Command "iscc.exe" -ErrorAction SilentlyContinue
    $isccPath = if ($isccCmd) { $isccCmd.Source } else { $null }
    if (-not $isccPath) {
        $candidates = @(
            "${env:LOCALAPPDATA}\Programs\Inno Setup 6\ISCC.exe",
            "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
            "${env:ProgramFiles}\Inno Setup 6\ISCC.exe"
        )
        foreach ($cand in $candidates) {
            if (Test-Path $cand) {
                $isccPath = $cand
                break
            }
        }
    }

    if ($isccPath) {
        Write-Host "==> Building Windows Installer via Inno Setup..." -ForegroundColor Cyan
        $isccArgs = @(
            "/DMyAppPublisher=$resolvedPublisher"
        )

        if ($shouldSign) {
            $isccArgs += "/DSignInstaller=1"
            $isccArgs += "/Sdropzone_signtool=powershell.exe -NoProfile -ExecutionPolicy Bypass -File `"$signScript`" -TargetPath `$f"
        }

        $isccArgs += "$PSScriptRoot\DROPZONE.iss"
        & $isccPath @isccArgs
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

        if ($shouldSign) {
            $setupExe = Join-Path $PSScriptRoot "output\DROPZONE-Setup-1.0.0-win-x64.exe"
            & $signScript -TargetPath $setupExe -VerifyOnly
        }
    }
    else {
        Write-Host "Inno Setup (ISCC.exe) not detected. Self-contained executable is ready at $publishedExe" -ForegroundColor Yellow
    }
}
finally {
    Pop-Location
}
