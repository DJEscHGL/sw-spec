# build_native_setup.ps1 - Native Single-File GUI Installer Builder for SW-Specification
param(
    [string]$Version = "",
    [switch]$CreateUpdateZip,
    [switch]$SkipTest
)

$ErrorActionPreference = "Stop"

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$repoDir   = Resolve-Path (Join-Path $scriptDir "..\..") | Select-Object -ExpandProperty Path
$rootDir   = Resolve-Path (Join-Path $repoDir "..") | Select-Object -ExpandProperty Path
$distDir   = Join-Path $repoDir "dist"
$stageDir  = Join-Path $distDir "payload_stage"
$zipPath   = Join-Path $distDir "payload.zip"
$outExe    = Join-Path $distDir "SWSpec_Setup.exe"
$rootExe   = Join-Path $rootDir "SWSpec_Setup.exe"
$updateZip = Join-Path $distDir "SWSpec_Update.zip"

if ([string]::IsNullOrWhiteSpace($Version)) {
    $propsPath = Join-Path $repoDir "Directory.Build.props"
    if (Test-Path $propsPath) {
        [xml]$propsXml = Get-Content -Path $propsPath -Raw -Encoding UTF8
        $Version = $propsXml.Project.PropertyGroup.InformationalVersion
        if ([string]::IsNullOrWhiteSpace($Version)) {
            $Version = $propsXml.Project.PropertyGroup.Version
        }
    }
    if ([string]::IsNullOrWhiteSpace($Version)) {
        $Version = "1.0.0-alpha"
    }
}
$Version = $Version.Trim().TrimStart('v', 'V')
$numericVersion = ($Version -split '[-+]')[0]
if ($numericVersion -notmatch '^\d+\.\d+\.\d+$') {
    $numericVersion = "1.0.0"
}
$assemblyVersion = "$numericVersion.0"

$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not (Test-Path $csc)) {
    throw "C# compiler not found at: $csc"
}

$icoPath = Join-Path $repoDir "src\SWSpec.UI\Assets\Icons\SWSpec.ico"
if (-not (Test-Path $icoPath)) {
    throw "Icon not found at: $icoPath"
}

$fontPath = Join-Path $repoDir "src\SWSpec.UI\Fonts\GOST-TypeA.ttf"
if (-not (Test-Path $fontPath)) {
    throw "Font not found at: $fontPath"
}

$manifestPath = Join-Path $scriptDir "app.manifest"
if (-not (Test-Path $manifestPath)) {
    throw "Application manifest not found at: $manifestPath"
}

Write-Host "==========================================================" -ForegroundColor Cyan
Write-Host " Building SW-Specification Native GUI Installer           " -ForegroundColor Cyan
Write-Host "==========================================================" -ForegroundColor Cyan

# 1. Prepare clean directories
if (Test-Path $stageDir) { Remove-Item -Path $stageDir -Recurse -Force }
if (Test-Path $zipPath)  { Remove-Item -Path $zipPath -Force }
if (-not (Test-Path $distDir)) { New-Item -ItemType Directory -Path $distDir -Force | Out-Null }
New-Item -ItemType Directory -Path $stageDir -Force | Out-Null

# 2. Publish native .NET 11 WPF applications (SWSpec.exe & SWSpec.Updater.exe)
Write-Host "Publishing native .NET 11 SWSpec.App and SWSpec.Updater (v$Version)..." -ForegroundColor Yellow
$appCsproj = Join-Path $repoDir "src\SWSpec.App\SWSpec.App.csproj"
$updaterCsproj = Join-Path $repoDir "src\SWSpec.Updater\SWSpec.Updater.csproj"

dotnet publish "$appCsproj" -c Release -m:1 --disable-build-servers -p:Version=$numericVersion -p:AssemblyVersion=$assemblyVersion -p:FileVersion=$assemblyVersion -p:InformationalVersion=$Version -o "$stageDir"
if ($LASTEXITCODE -ne 0) { throw "dotnet publish SWSpec.App failed!" }

dotnet publish "$updaterCsproj" -c Release -m:1 --disable-build-servers -p:Version=$numericVersion -p:AssemblyVersion=$assemblyVersion -p:FileVersion=$assemblyVersion -p:InformationalVersion=$Version -o "$stageDir"
if ($LASTEXITCODE -ne 0) { throw "dotnet publish SWSpec.Updater failed!" }

# Remove debug symbols and unused .NET comhost (we ship the .NET Framework 4.8 COM Add-In below for SolidWorks compatibility)
Get-ChildItem -Path $stageDir -Filter "*.pdb" -ErrorAction SilentlyContinue | Remove-Item -Force -ErrorAction SilentlyContinue
$comhostTmp = Join-Path $stageDir "SWSpec.AddIn.comhost.dll"
if (Test-Path $comhostTmp) { Remove-Item $comhostTmp -Force -ErrorAction SilentlyContinue }

$launcherOut = Join-Path $stageDir "SWSpec.exe"
Copy-Item -Path $launcherOut -Destination (Join-Path $scriptDir "SWSpec.exe") -Force
Copy-Item -Path $icoPath -Destination (Join-Path $stageDir "SWSpec.ico") -Force

# 3. Compile uninstall.exe (Uninstaller)
Write-Host "Compiling uninstall.exe..." -ForegroundColor Yellow
$uninstallerCs = Join-Path $scriptDir "SWSpecUninstaller.cs"
$uninstallerOut = Join-Path $stageDir "uninstall.exe"
$cscArgs = @(
    "/target:winexe",
    "/optimize+",
    "/platform:x64",
    "/win32icon:$icoPath",
    "/win32manifest:$manifestPath",
    "/out:$uninstallerOut",
    "/r:System.Windows.Forms.dll,System.Drawing.dll",
    "$uninstallerCs"
)
& $csc $cscArgs
if ($LASTEXITCODE -ne 0) { throw "Compilation of uninstall.exe failed!" }
Copy-Item -Path $uninstallerOut -Destination (Join-Path $scriptDir "uninstall.exe") -Force

# 4. Compile SWSpec.AddIn.dll (SolidWorks COM Add-In)
Write-Host "Compiling SWSpec.AddIn.dll..." -ForegroundColor Yellow
$addinCs = Join-Path $scriptDir "SWSpecAddIn.cs"
$addinOut = Join-Path $stageDir "SWSpec.AddIn.dll"
$libDir = Join-Path $scriptDir "lib"
$swInterop = Join-Path $libDir "SolidWorks.Interop.sldworks.dll"
$swPubInterop = Join-Path $libDir "SolidWorks.Interop.swpublished.dll"
$swConstInterop = Join-Path $libDir "SolidWorks.Interop.swconst.dll"

if (-not (Test-Path $swInterop)) {
    $swDefaultDir = "C:\Program Files\SOLIDWORKS Corp\SOLIDWORKS"
    $swInterop = Join-Path $swDefaultDir "SolidWorks.Interop.sldworks.dll"
    $swPubInterop = Join-Path $swDefaultDir "SolidWorks.Interop.swpublished.dll"
    $swConstInterop = Join-Path $swDefaultDir "SolidWorks.Interop.swconst.dll"
}

if (-not (Test-Path $swInterop)) {
    $nugetRoot = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { Join-Path $env:USERPROFILE ".nuget\packages" }
    if (Test-Path $nugetRoot) {
        $swInterop = Get-ChildItem -Path (Join-Path $nugetRoot "solidworks.interop.sldworks") -Filter "SolidWorks.Interop.sldworks.dll" -Recurse -ErrorAction SilentlyContinue | Select-Object -First 1 -ExpandProperty FullName
        $swPubInterop = Get-ChildItem -Path (Join-Path $nugetRoot "solidworks.interop.swpublished") -Filter "SolidWorks.Interop.swpublished.dll" -Recurse -ErrorAction SilentlyContinue | Select-Object -First 1 -ExpandProperty FullName
        $swConstInterop = Get-ChildItem -Path (Join-Path $nugetRoot "solidworks.interop.swconst") -Filter "SolidWorks.Interop.swconst.dll" -Recurse -ErrorAction SilentlyContinue | Select-Object -First 1 -ExpandProperty FullName
    }
}

if (-not ($swInterop -and (Test-Path $swInterop))) {
    throw "SolidWorks Interop assemblies not found in installer/Native/lib, SolidWorks install directory, or NuGet cache."
}

$cscArgs = @(
    "/target:library",
    "/optimize+",
    "/platform:x64",
    "/out:$addinOut",
    "/r:System.Windows.Forms.dll,System.Drawing.dll",
    "/link:$swInterop",
    "/link:$swPubInterop",
    "/link:$swConstInterop",
    "$addinCs"
)
& $csc $cscArgs
if ($LASTEXITCODE -ne 0) { throw "Compilation of SWSpec.AddIn.dll failed!" }
Copy-Item -Path $addinOut -Destination (Join-Path $scriptDir "SWSpec.AddIn.dll") -Force

# 5. Generate Registry Scripts
Write-Host "Generating Add-In registry scripts..." -ForegroundColor Yellow
$regProc = Start-Process -FilePath $launcherOut -ArgumentList "--generate-reg" -Wait -PassThru -NoNewWindow
if ($regProc.ExitCode -ne 0) { throw "Failed to generate registry scripts (exit code $($regProc.ExitCode))" }

# 6. Populate Payload
Write-Host "Populating installation payload..." -ForegroundColor Yellow

# Emergency Add-In removal scripts (copy only when present outside repo)
foreach ($unregName in @("unregister_addin.bat", "unregister_addin.ps1", "unregister_addin.reg")) {
    $unregSrc = Join-Path $rootDir $unregName
    if (Test-Path $unregSrc) {
        Copy-Item -Path $unregSrc -Destination (Join-Path $stageDir $unregName) -Force
    }
}

# Icon and Fonts
Copy-Item -Path $icoPath -Destination (Join-Path $stageDir "SWSpec.ico") -Force
$stageFonts = Join-Path $stageDir "Fonts"
New-Item -ItemType Directory -Path $stageFonts -Force | Out-Null
Copy-Item -Path $fontPath -Destination (Join-Path $stageFonts "GOST-TypeA.ttf") -Force

# Configs, profiles, and templates
$stageConfig = Join-Path $stageDir "config"
Copy-Item -Path (Join-Path $repoDir "config") -Destination $stageConfig -Recurse -Force

# Templates
$stageTemplates = Join-Path $stageDir "templates"
Copy-Item -Path (Join-Path $repoDir "templates") -Destination $stageTemplates -Recurse -Force

# Tools
$stageTools = Join-Path $stageDir "tools"
New-Item -ItemType Directory -Path $stageTools -Force | Out-Null
Copy-Item -Path (Join-Path $repoDir "tools\export_pdf.py") -Destination (Join-Path $stageTools "export_pdf.py") -Force

# Documentation & License
Copy-Item -Path (Join-Path $repoDir "CHANGELOG.md") -Destination (Join-Path $stageDir "CHANGELOG.md") -Force
Copy-Item -Path (Join-Path $repoDir "README.md") -Destination (Join-Path $stageDir "README.md") -Force
Copy-Item -Path (Join-Path $repoDir "LICENSE") -Destination (Join-Path $stageDir "LICENSE") -Force

# 7. Compress Payload into payload.zip (and optional SWSpec_Update.zip)
Write-Host "Compressing payload to archive..." -ForegroundColor Yellow
[System.Reflection.Assembly]::LoadWithPartialName("System.IO.Compression.FileSystem") | Out-Null
[System.IO.Compression.ZipFile]::CreateFromDirectory($stageDir, $zipPath, [System.IO.Compression.CompressionLevel]::Optimal, $false)
$zipSizeKb = [math]::Round((Get-Item $zipPath).Length / 1KB, 1)
Write-Host "Payload archive created: $zipPath ($zipSizeKb KB)" -ForegroundColor Green

if ($CreateUpdateZip) {
    Write-Host "Creating auto-update package SWSpec_Update.zip..." -ForegroundColor Yellow
    $updateStage = Join-Path $distDir "update_stage"
    if (Test-Path $updateStage) { Remove-Item -Path $updateStage -Recurse -Force }
    New-Item -ItemType Directory -Path $updateStage -Force | Out-Null
    Copy-Item -Path "$stageDir\*" -Destination $updateStage -Recurse -Force

    $updateUserSettings = Join-Path $updateStage "config\user_settings.json"
    if (Test-Path $updateUserSettings) { Remove-Item -Path $updateUserSettings -Force -ErrorAction SilentlyContinue }
    $updateProfilesDir = Join-Path $updateStage "config\profiles"
    if (Test-Path $updateProfilesDir) {
        Get-ChildItem -Path $updateProfilesDir -Filter "*.json" | Where-Object { $_.Name -ne "default.json" } | Remove-Item -Force -ErrorAction SilentlyContinue
    }

    if (Test-Path $updateZip) { Remove-Item -Path $updateZip -Force }
    [System.IO.Compression.ZipFile]::CreateFromDirectory($updateStage, $updateZip, [System.IO.Compression.CompressionLevel]::Optimal, $false)
    Remove-Item -Path $updateStage -Recurse -Force -ErrorAction SilentlyContinue
    $updateSizeMb = [math]::Round((Get-Item $updateZip).Length / 1MB, 2)
    Write-Host "Update package created: $updateZip ($updateSizeMb MB)" -ForegroundColor Green
}

# 8. Compile SWSpec_Setup.exe (Single-file self-extracting GUI installer)
Write-Host "Compiling SWSpec_Setup.exe (v$Version)..." -ForegroundColor Yellow
$setupCs = Join-Path $scriptDir "SWSpecSetup.cs"
$versionInfoCs = Join-Path ([System.IO.Path]::GetTempPath()) "SWSpecSetupVersion_$([Guid]::NewGuid().ToString('N').Substring(0,8)).g.cs"
@"
using System.Reflection;
[assembly: AssemblyVersion("$assemblyVersion")]
[assembly: AssemblyFileVersion("$assemblyVersion")]
[assembly: AssemblyInformationalVersion("$Version")]
"@ | Set-Content -Path $versionInfoCs -Encoding UTF8

try {
    $cscArgs = @(
        "/target:winexe",
        "/optimize+",
        "/platform:x64",
        "/win32icon:$icoPath",
        "/win32manifest:$manifestPath",
        "/resource:$icoPath,AppIcon",
        "/resource:$zipPath,Payload",
        "/r:C:\Windows\Microsoft.NET\Framework64\v4.0.30319\WPF\PresentationCore.dll",
        "/r:C:\Windows\Microsoft.NET\Framework64\v4.0.30319\WPF\PresentationFramework.dll",
        "/r:C:\Windows\Microsoft.NET\Framework64\v4.0.30319\WPF\WindowsBase.dll",
        "/r:System.Xaml.dll",
        "/r:System.dll",
        "/r:System.IO.Compression.dll",
        "/r:System.IO.Compression.FileSystem.dll",
        "/r:Microsoft.CSharp.dll",
        "/out:$outExe",
        "$setupCs",
        "$versionInfoCs"
    )
    & $csc $cscArgs
    if ($LASTEXITCODE -ne 0) { throw "Compilation of SWSpec_Setup.exe failed!" }
}
finally {
    if (Test-Path $versionInfoCs) { Remove-Item -Path $versionInfoCs -Force -ErrorAction SilentlyContinue }
}

$exeSizeKb = [math]::Round((Get-Item $outExe).Length / 1KB, 1)
Write-Host "Installer executable created successfully: $outExe ($exeSizeKb KB)" -ForegroundColor Green

# 9. Copy to workspace root when parent directory differs from repo root
if ($rootDir -and (Test-Path $rootDir) -and ($rootDir -ne $distDir)) {
    Copy-Item -Path $outExe -Destination $rootExe -Force -ErrorAction SilentlyContinue
    if (Test-Path $rootExe) {
        Write-Host "Copied installer to workspace root: $rootExe" -ForegroundColor Green
    }
}

# 10. Clean up staging directory and intermediate zip
Remove-Item -Path $stageDir -Recurse -Force
Remove-Item -Path $zipPath -Force

# 11. Self-Test / Verification
if (-not $SkipTest) {
    Write-Host "Running automated silent test installation..." -ForegroundColor Yellow
    $testDir = Join-Path ([System.IO.Path]::GetTempPath()) "SWSpec_TestInstall_$([Guid]::NewGuid().ToString('N').Substring(0,8))"
    try {
        $p = Start-Process -FilePath $outExe -ArgumentList @("/s", "/dir=$testDir") -Wait -PassThru -NoNewWindow
        if ($p.ExitCode -ne 0) { throw "Test silent installation returned error code $($p.ExitCode)" }
        
        $requiredFiles = @(
            "SWSpec.exe",
            "SWSpec.dll",
            "SWSpec.Core.dll",
            "SWSpec.UI.dll",
            "SWSpec.SolidWorks.dll",
            "SWSpec.AddIn.dll",
            "SWSpec.Updater.exe",
            "uninstall.exe",
            "SWSpec.ico",
            "Fonts\GOST-TypeA.ttf",
            "config\settings.json",
            "config\i18n\ru-RU.json",
            "config\profiles\default.json",
            "config\templates\gost_2_106_a4_vector.json"
        )
        
        foreach ($rf in $requiredFiles) {
            $p = Join-Path $testDir $rf
            if (-not (Test-Path $p)) {
                throw "Missing required installed file: $rf (at $p)"
            }
        }
        Write-Host "All verification checks passed!" -ForegroundColor Green
    }
    finally {
        # Clean up test install directory
        if (Test-Path $testDir) {
            Remove-Item -Path $testDir -Recurse -Force -ErrorAction SilentlyContinue
        }
    }
}

Write-Host "==========================================================" -ForegroundColor Cyan
Write-Host " SW-Specification Installer Build Complete!               " -ForegroundColor Cyan
Write-Host " Binary: $rootExe ($exeSizeKb KB)                         " -ForegroundColor Cyan
Write-Host "==========================================================" -ForegroundColor Cyan
