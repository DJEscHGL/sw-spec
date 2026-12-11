<#
.SYNOPSIS
  Скрипт автоматизированной сборки релизных пакетов SW-Specification (.NET 11):
  - Восстановление, сборка и прогон модульных тестов решения SWSpec.sln
  - Сборка нативного однофайлового GUI-инсталлятора SWSpec_Setup.exe (csc.exe + .NET 11 WPF payload + .NET 4.8 COM Add-In)
  - Формирование архива автообновления SWSpec_Update.zip (с защитой user_settings.json и профилей)
  - Генерация файла контрольных сумм SHA256SUMS.txt
.PARAMETER Configuration
  Конфигурация сборки (по умолчанию: Release).
.PARAMETER Version
  Версия пакета (если не указана — берется из Directory.Build.props).
.PARAMETER SkipTests
  Пропустить выполнение модульных тестов перед упаковкой.
.PARAMETER SkipInstaller
  Пропустить сборку инсталлятора SWSpec_Setup.exe (собирает только SWSpec_Update.zip).
#>
param(
    [string]$Configuration = "Release",
    [string]$Version = "",
    [switch]$SkipTests,
    [switch]$SkipInstaller
)

$ErrorActionPreference = "Stop"

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$repoRoot  = Split-Path -Parent $scriptDir
$solution  = Join-Path $repoRoot "SWSpec.sln"
$distDir   = Join-Path $repoRoot "dist"

if ([string]::IsNullOrWhiteSpace($Version)) {
    $propsPath = Join-Path $repoRoot "Directory.Build.props"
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
    throw "Некорректный формат версии: '$Version'. Ожидается SemVer вида 1.0.0 или 1.0.0-alpha."
}
$assemblyVersion = "$numericVersion.0"

Write-Host "==========================================================" -ForegroundColor Cyan
Write-Host " SW-Specification: Release Build & Packaging (v$Version)" -ForegroundColor Cyan
Write-Host "==========================================================" -ForegroundColor Cyan

# 1. Clean output directory
Write-Host "`n[1/5] Подготовка каталога dist..." -ForegroundColor Yellow
if (Test-Path $distDir) {
    Remove-Item -Path $distDir -Recurse -Force -ErrorAction SilentlyContinue
}
New-Item -ItemType Directory -Path $distDir -Force | Out-Null

# 2. Restore and Build
Write-Host "`n[2/5] Восстановление зависимостей и сборка решения ($Configuration)..." -ForegroundColor Yellow
$assetsCheck = Join-Path $repoRoot "tests\SWSpec.Core.Tests\obj\project.assets.json"
dotnet restore $solution
if ($LASTEXITCODE -ne 0) {
    if ($env:GITHUB_ACTIONS -ne "true" -and (Test-Path $assetsCheck)) {
        Write-Warning "dotnet restore не удалось (возможно, локальный firewall). Используем существующий кэш (--no-restore)."
    } else {
        throw "Ошибка восстановления NuGet зависимостей."
    }
}

dotnet build $solution --configuration $Configuration --no-restore -m:1 --disable-build-servers `
    -p:Version=$numericVersion -p:AssemblyVersion=$assemblyVersion -p:FileVersion=$assemblyVersion -p:InformationalVersion=$Version
if ($LASTEXITCODE -ne 0) { throw "Ошибка сборки решения." }

# 3. Run Tests
if (-not $SkipTests) {
    Write-Host "`n[3/5] Запуск модульных тестов..." -ForegroundColor Yellow
    dotnet test $solution --configuration $Configuration --no-build --verbosity minimal -m:1 --disable-build-servers
    if ($LASTEXITCODE -ne 0) { throw "Модульные тесты завершились с ошибкой." }
} else {
    Write-Host "`n[3/5] Прогон тестов пропущен (-SkipTests)." -ForegroundColor DarkGray
}

# 4. Build Native Setup + Update Zip Package
Write-Host "`n[4/5] Упаковка SWSpec_Update.zip и сборка SWSpec_Setup.exe..." -ForegroundColor Yellow
if ($SkipInstaller) {
    $stageDir = Join-Path $distDir "update_staging"
    New-Item -ItemType Directory -Path $stageDir -Force | Out-Null

    dotnet publish (Join-Path $repoRoot "src\SWSpec.App\SWSpec.App.csproj") -c $Configuration -m:1 --disable-build-servers `
        -p:Version=$numericVersion -p:AssemblyVersion=$assemblyVersion -p:FileVersion=$assemblyVersion -p:InformationalVersion=$Version -o $stageDir
    if ($LASTEXITCODE -ne 0) { throw "Ошибка публикации SWSpec.App." }

    dotnet publish (Join-Path $repoRoot "src\SWSpec.Updater\SWSpec.Updater.csproj") -c $Configuration -m:1 --disable-build-servers `
        -p:Version=$numericVersion -p:AssemblyVersion=$assemblyVersion -p:FileVersion=$assemblyVersion -p:InformationalVersion=$Version -o $stageDir
    if ($LASTEXITCODE -ne 0) { throw "Ошибка публикации SWSpec.Updater." }

    Get-ChildItem -Path $stageDir -Filter "*.pdb" -ErrorAction SilentlyContinue | Remove-Item -Force -ErrorAction SilentlyContinue
    $stageFontsDir = Join-Path $stageDir "Fonts"
    New-Item -ItemType Directory -Path $stageFontsDir -Force | Out-Null
    Copy-Item -Path (Join-Path $repoRoot "src\SWSpec.UI\Fonts\GOST-TypeA.ttf") -Destination (Join-Path $stageFontsDir "GOST-TypeA.ttf") -Force
    Copy-Item -Path (Join-Path $repoRoot "config") -Destination (Join-Path $stageDir "config") -Recurse -Force
    $stageTemplatesDir = Join-Path $stageDir "templates"
    Copy-Item -Path (Join-Path $repoRoot "templates") -Destination $stageTemplatesDir -Recurse -Force
    $dupTemplatesFonts = Join-Path $stageTemplatesDir "fonts"
    if (Test-Path $dupTemplatesFonts) { Remove-Item -Path $dupTemplatesFonts -Recurse -Force }
    $userSettingsPath = Join-Path $stageDir "config\user_settings.json"
    if (Test-Path $userSettingsPath) { Remove-Item $userSettingsPath -Force -ErrorAction SilentlyContinue }
    $profilesPath = Join-Path $stageDir "config\profiles"
    if (Test-Path $profilesPath) {
        Get-ChildItem -Path $profilesPath -Filter "*.json" | Where-Object { $_.Name -ne "default.json" } | Remove-Item -Force -ErrorAction SilentlyContinue
    }

    $updateZipPath = Join-Path $distDir "SWSpec_Update.zip"
    [System.Reflection.Assembly]::LoadWithPartialName("System.IO.Compression.FileSystem") | Out-Null
    [System.IO.Compression.ZipFile]::CreateFromDirectory($stageDir, $updateZipPath, [System.IO.Compression.CompressionLevel]::Optimal, $false)
    Remove-Item -Path $stageDir -Recurse -Force -ErrorAction SilentlyContinue
} else {
    $nativeScript = Join-Path $repoRoot "installer\Native\build_native_setup.ps1"
    & $nativeScript -Version $Version -CreateUpdateZip -SkipTest
    if ($LASTEXITCODE -ne 0) { throw "Ошибка сборки инсталлятора и пакета обновлений." }
}

# 5. Compute SHA-256 Checksums
Write-Host "`n[5/5] Генерация контрольных сумм SHA-256..." -ForegroundColor Yellow
$checksumFile = Join-Path $distDir "SHA256SUMS.txt"
$assets = Get-ChildItem -Path $distDir -File | Where-Object { $_.Name -in @("SWSpec_Setup.exe", "SWSpec_Update.zip") }
$lines = foreach ($asset in $assets) {
    $hash = (Get-FileHash -Path $asset.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
    "$hash  $($asset.Name)"
}
$lines | Set-Content -Path $checksumFile -Encoding UTF8

Write-Host "`n=== Сборка релизных артефактов успешно завершена! ===" -ForegroundColor Green
Get-ChildItem -Path $distDir -File | Select-Object Name, Length, LastWriteTime | Format-Table -AutoSize
