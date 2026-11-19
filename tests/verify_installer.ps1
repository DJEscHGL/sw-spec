# verify_installer.ps1 - End-to-end verification of SWSpec_Setup.exe
$ErrorActionPreference = "Stop"

$setupExe = "D:\Antigravity\SWSpec\SWSpec_Setup.exe"
if (-not (Test-Path $setupExe)) {
    throw "Installer executable not found: $setupExe"
}

$tempDir = Join-Path ([System.IO.Path]::GetTempPath()) ("SWSpec_Verify_" + [Guid]::NewGuid().ToString("N").Substring(0, 8))
Write-Host "1. Testing silent installation into: $tempDir" -ForegroundColor Cyan

$proc = Start-Process -FilePath $setupExe -ArgumentList @("/s", "/dir=$tempDir") -Wait -PassThru -NoNewWindow
if ($proc.ExitCode -ne 0) {
    throw "Installer returned failure exit code: $($proc.ExitCode)"
}
Write-Host "Installer finished with code 0 (Success)!" -ForegroundColor Green

Write-Host "2. Checking required files in target folder..." -ForegroundColor Cyan
$required = @(
    "SWSpec.exe",
    "SWSpec.AddIn.dll",
    "uninstall.exe",
    "run_preview.ps1",
    "run_preview.bat",
    "SWSpec.ico",
    "Fonts\GOST-TypeA.ttf",
    "config\settings.json",
    "config\materials.json",
    "config\groups.json",
    "config\property_mappings.json",
    "config\i18n\ru-RU.json",
    "config\i18n\en-US.json",
    "config\profiles\default.json",
    "config\profiles\team_b.json",
    "config\templates\gost_2_106_a4_vector.json",
    "templates\formats\a4_format.json",
    "templates\tables\blank_dimensions.json",
    "tools\export_pdf.py",
    "install_addin.reg",
    "uninstall_addin.reg"
)

foreach ($item in $required) {
    $full = Join-Path $tempDir $item
    if (-not (Test-Path $full)) {
        throw "Verification failed: missing file $item at $full"
    }
    Write-Host "  [OK] $item ($((Get-Item $full).Length) bytes)" -ForegroundColor Gray
}

Write-Host "3. Verifying Add-In registration scripts..." -ForegroundColor Cyan
$regContent = Get-Content -Path (Join-Path $tempDir "install_addin.reg") -Raw
if ($regContent -match "4F8F0A2B-3B2C-4E7E-8D2A-9A2E8B3F4A10") {
    Write-Host "  [OK] install_addin.reg contains valid AddIn GUID & keys" -ForegroundColor Green
} else {
    throw "install_addin.reg does not contain expected GUID"
}

Write-Host "4. Testing launcher CLI (--generate-reg)..." -ForegroundColor Cyan
$launcher = Join-Path $tempDir "SWSpec.exe"
$pLaunch = Start-Process -FilePath $launcher -ArgumentList @("--generate-reg") -WorkingDirectory $tempDir -Wait -PassThru -NoNewWindow
if ($pLaunch.ExitCode -ne 0) {
    throw "SWSpec.exe --generate-reg failed with code $($pLaunch.ExitCode)"
}
Write-Host "  [OK] SWSpec.exe CLI executed successfully (code 0)" -ForegroundColor Green

Write-Host "5. Testing uninstaller execution silently..." -ForegroundColor Cyan
$unExe = Join-Path $tempDir "uninstall.exe"
$procUn = Start-Process -FilePath $unExe -ArgumentList @("/s") -WorkingDirectory $tempDir -Wait -PassThru -NoNewWindow
if ($procUn.ExitCode -ne 0) {
    throw "Uninstaller returned failure exit code: $($procUn.ExitCode)"
}
Write-Host "  [OK] Uninstaller finished with code 0 (Success)!" -ForegroundColor Green

# Clean up tempDir
Start-Sleep -Seconds 3
if (Test-Path $tempDir) {
    Remove-Item -Path $tempDir -Recurse -Force -ErrorAction SilentlyContinue
}

Write-Host "`nAll end-to-end installer verification tests passed successfully!" -ForegroundColor Green
