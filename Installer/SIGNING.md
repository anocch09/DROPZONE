# DROPZONE Windows Authenticode Code Signing Guide

## 1. Certificate Requirements

To distribute **DROPZONE** publicly without `"Unknown publisher"` warnings, use a real code-signing certificate issued by a Certificate Authority trusted by the Microsoft Trusted Root Program (with Extended Key Usage `Code Signing`, OID `1.3.6.1.5.5.7.3.3`):

- **Standard / Organization Validation (OV) Code Signing Certificate** (issued to an organization or verified individual on a FIPS 140-2/3 hardware token or HSM per CA/Browser Forum rules):
  - Displays your verified publisher name instead of `"Unknown publisher"`.
  - Microsoft Defender SmartScreen reputation builds over time as downloads and signed telemetry accumulate.
- **Extended Validation (EV) Code Signing Certificate** (stored on a hardware token / HSM):
  - Undergoes strict organization vetting and historically establishes SmartScreen reputation more quickly, though SmartScreen decisions still depend on Microsoft's reputation service and download telemetry.
- **Microsoft Azure Artifact Signing (Trusted Signing)** (cloud HSM):
  - Supported via `signtool.exe` with the Azure Artifact Signing dlib (`Azure.CodeSigning.Dlib`) for verified organizations/developers.

> **Important:** Self-signed certificates are only trusted on machines where you manually install them into the Local Machine `Trusted Root Certification Authorities` store. They do **not** establish public Windows or SmartScreen trust.

## 2. Prerequisites

1. **Windows 10/11 SDK** (`Signing Tools for Desktop Apps` -> provides `signtool.exe`).
2. **Inno Setup 6** (`ISCC.exe`) for compiling [DROPZONE.iss](DROPZONE.iss).
3. Set `DROPZONE_PUBLISHER` (or pass `-Publisher`) to match the exact **Subject Organization / Common Name** on your certificate so the PE metadata (`Company`, `Authors`, `Copyright`) and Inno Setup `AppPublisher` / `VersionInfoCompany` match your certificate.

## 3. Secure Configuration (Never Commit Secrets)

### Option A — Windows Certificate Store / Hardware Token (Recommended)
Import your certificate into `CurrentUser\My` (or plug in your EV token) and set:
```powershell
$env:DROPZONE_PUBLISHER = "Your Legal Name or Company"
$env:DROPZONE_SIGN_CERT_THUMBPRINT = "YOUR_40_CHAR_CERT_THUMBPRINT"
$env:DROPZONE_SIGN_CERT_STORE_LOCATION = "CurrentUser" # or "LocalMachine"
$env:DROPZONE_SIGN_TIMESTAMP_URL = "http://timestamp.digicert.com"
```

### Option B — Protected PFX in CI/CD Secrets
```powershell
$env:DROPZONE_PUBLISHER = "Your Legal Name or Company"
$env:DROPZONE_SIGN_PFX_PATH = "C:\secure-ci-temp\codesign.pfx"
$env:DROPZONE_SIGN_PFX_PASSWORD = "<secret-from-ci-vault>"
$env:DROPZONE_SIGN_TIMESTAMP_URL = "http://timestamp.digicert.com"
```

## 4. Build, Sign & Verify Commands

Run the full Release build, unit/integration tests, single-file publish, SHA-256 Authenticode signing (executable + uninstaller + installer), and signature verification:
```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File Installer\Build-Release.ps1 -RequireSigning
```

To sign or verify individual binaries manually:
```powershell
# Sign an artifact using the configured env vars
powershell -NoProfile -ExecutionPolicy Bypass -File Installer\Sign-Artifacts.ps1 -TargetPath "DROPZONE\bin\Release\net10.0-windows\win-x64\publish\DROPZONE.exe"

# Verify Authenticode signature & RFC 3161 timestamp
signtool.exe verify /pa /v "Installer\output\DROPZONE-Setup-1.0.0-win-x64.exe"
Get-AuthenticodeSignature "Installer\output\DROPZONE-Setup-1.0.0-win-x64.exe" | Format-List Status, StatusMessage, SignerCertificate, TimeStamperCertificate
```
