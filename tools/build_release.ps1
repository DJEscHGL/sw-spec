<#
.SYNOPSIS
  Скрипт автоматизированной сборки релизных пакетов SW-Specification:
  - Сборка и публикация исполняемых файлов (.NET 8 WinExe, COM-сервер, Updater)
  - Формирование пакета обновлений SWSpec_Update.zip (без пользовательских настроек)
  - Компиляция инсталлятора SWSpec_Setup.exe с помощью Inno Setup 6 (если установлен iscc)
.PARAMETER Configuration
  Конфигурация сборки (по умолчанию: Release).
.PARAMETER Version
  Версия пакета (по умолчанию: 1.0.0-alpha).
.PARAMETER SkipTests
  Пропустить выполнение модульных тестов перед публикацией.
.PARAMETER SkipInstaller
  Пропустить вызов компилятора Inno Setup.
#>
param(
    [string]$Configuration = "Release",
    [string]$Version = "1.0.0-alpha",
    [switch]$SkipTests,
    [switch]$SkipInstaller
)

$ErrorActionPreference = "Stop"

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$repoRoot  = Split-Path -Parent $scriptDir
$solution  = Join-Path $repoRoot "SWSpec.sln"
$distDir   = Join-Path $repoRoot "dist"
$pubDir    = Join-Path $repoRoot "publish"

Write-Host "==========================================================" -ForegroundColor Cyan
Write-Host " SW-Specification: Release Build & Packaging (v$Version)" -ForegroundColor Cyan
Write-Host "==========================================================" -ForegroundColor Cyan

# 1. Clean output directories
Write-Host "`n[1/6] Подготовка выходных каталогов..." -ForegroundColor Yellow
if (Test-Path $distDir) {
    Remove-Item -Path $distDir -Recurse -Force -ErrorAction SilentlyContinue
}
if (Test-Path $pubDir) {
    Remove-Item -Path $pubDir -Recurse -Force -ErrorAction SilentlyContinue
}
New-Item -ItemType Directory -Path $distDir -Force | Out-Null
New-Item -ItemType Directory -Path $pubDir -Force | Out-Null

# 2. Restore and Build
Write-Host "`n[2/6] Восстановление зависимостей и сборка решения ($Configuration)..." -ForegroundColor Yellow
dotnet restore $solution
if ($LASTEXITCODE -ne 0) { throw "Ошибка восстановления NuGet зависимостей." }

dotnet build $solution --configuration $Configuration --no-restore
if ($LASTEXITCODE -ne 0) { throw "Ошибка сборки решения." }

# 3. Run Tests
if (-not $SkipTests) {
    Write-Host "`n[3/6] Запуск модульных тестов..." -ForegroundColor Yellow
    dotnet test $solution --configuration $Configuration --no-build --verbosity minimal
    if ($LASTEXITCODE -ne 0) { throw "Модульные тесты завершились с ошибкой." }
} else {
    Write-Host "`n[3/6] Прогон тестов пропущен (-SkipTests)." -ForegroundColor DarkGray
}

# 4. Publish Standalone App and Updater
Write-Host "`n[4/6] Публикация исполняемых файлов в $pubDir..." -ForegroundColor Yellow
$appProj     = Join-Path $repoRoot "src\SWSpec.App\SWSpec.App.csproj"
$updaterProj = Join-Path $repoRoot "src\SWSpec.Updater\SWSpec.Updater.csproj"
$addinProj   = Join-Path $repoRoot "src\SWSpec.AddIn\SWSpec.AddIn.csproj"

dotnet publish $appProj -c $Configuration -o $pubDir --no-build
if ($LASTEXITCODE -ne 0) { throw "Ошибка публикации SWSpec.App." }

dotnet publish $updaterProj -c $Configuration -o $pubDir --no-build
if ($LASTEXITCODE -ne 0) { throw "Ошибка публикации SWSpec.Updater." }

# Verify and ensure SWSpec.AddIn.comhost.dll is copied
$comHostSource = Join-Path $repoRoot "src\SWSpec.AddIn\bin\$Configuration\net8.0-windows\SWSpec.AddIn.comhost.dll"
$comHostDest   = Join-Path $pubDir "SWSpec.AddIn.comhost.dll"
if (Test-Path $comHostSource) {
    Copy-Item -Path $comHostSource -Destination $comHostDest -Force
    Write-Host "  -> SWSpec.AddIn.comhost.dll скопирован в каталог публикации." -ForegroundColor Green
}

# Copy configs and templates into publish directory for standalone execution
$pubConfigDir = Join-Path $pubDir "config"
$pubTplDir    = Join-Path $pubDir "templates"
Copy-Item -Path (Join-Path $repoRoot "config") -Destination $pubDir -Recurse -Force
Copy-Item -Path (Join-Path $repoRoot "templates") -Destination $pubDir -Recurse -Force

# Remove any accidental local user cache / dev settings from publish directory
$pubUserSettings = Join-Path $pubConfigDir "user_settings.json"
if (Test-Path $pubUserSettings) {
    Remove-Item -Path $pubUserSettings -Force -ErrorAction SilentlyContinue
}

# 5. Create SWSpec_Update.zip (binaries and templates, excluding user profiles and user settings)
Write-Host "`n[5/6] Создание архива обновления SWSpec_Update.zip..." -ForegroundColor Yellow
$updateStaging = Join-Path $distDir "update_staging"
New-Item -ItemType Directory -Path $updateStaging -Force | Out-Null

# Copy everything from publish directory to staging
Copy-Item -Path "$pubDir\*" -Destination $updateStaging -Recurse -Force

# Exclude user settings and custom profiles from update package (protect user data!)
$stagingUserSettings = Join-Path $updateStaging "config\user_settings.json"
if (Test-Path $stagingUserSettings) {
    Remove-Item $stagingUserSettings -Force -ErrorAction SilentlyContinue
}
# Keep only default.json in profiles for fresh updates
$stagingProfiles = Join-Path $updateStaging "config\profiles"
if (Test-Path $stagingProfiles) {
    Get-ChildItem -Path $stagingProfiles -Filter "*.json" | Where-Object { $_.Name -ne "default.json" } | Remove-Item -Force -ErrorAction SilentlyContinue
}

$updateZipPath = Join-Path $distDir "SWSpec_Update.zip"
if (Test-Path $updateZipPath) { Remove-Item $updateZipPath -Force }
Compress-Archive -Path "$updateStaging\*" -DestinationPath $updateZipPath -Force
Remove-Item -Path $updateStaging -Recurse -Force -ErrorAction SilentlyContinue

$zipItem = Get-Item $updateZipPath
$zipSizeMb = [math]::Round($zipItem.Length / 1MB, 2)
Write-Host "  -> Архив обновления создан: $updateZipPath ($zipSizeMb МБ)" -ForegroundColor Green

# 6. Inno Setup Compilation (SWSpec_Setup.exe)
Write-Host "`n[6/6] Компиляция установщика Inno Setup..." -ForegroundColor Yellow
if ($SkipInstaller) {
    Write-Host "  -> Создание инсталлятора пропущено (-SkipInstaller)." -ForegroundColor DarkGray
} else {
    $issScript = Join-Path $repoRoot "installer\InnoSetup\SWSpec_Setup.iss"
    $isccPaths = @(
        (Get-Command iscc.exe -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source -ErrorAction SilentlyContinue),
        "${env:ProgramFiles(x86)}\Inno Setup 6\iscc.exe",
        "${env:ProgramFiles}\Inno Setup 6\iscc.exe",
        "$env:LOCALAPPDATA\Programs\Inno Setup 6\iscc.exe"
    ) | Where-Object { $_ -and (Test-Path $_) }

    $iscc = $isccPaths | Select-Object -First 1

    if ($iscc) {
        Write-Host "  -> Найден компилятор Inno Setup: $iscc" -ForegroundColor Gray
        $issArgs = @(
            "/Q",
            "/DSourceDir=$pubDir",
            "/DOutputDir=$distDir",
            "/DAppVersion=$Version",
            "/DRepoRoot=$repoRoot",
            "`"$issScript`""
        )
        $p = Start-Process -FilePath $iscc -ArgumentList $issArgs -NoNewWindow -Wait -PassThru
        if ($p.ExitCode -eq 0) {
            $setupExe = Join-Path $distDir "SWSpec_Setup.exe"
            if (Test-Path $setupExe) {
                $exeItem = Get-Item $setupExe
                $exeSizeMb = [math]::Round($exeItem.Length / 1MB, 2)
                Write-Host "  -> Инсталлятор успешно создан: $setupExe ($exeSizeMb МБ)" -ForegroundColor Green
            } else {
                Write-Warning "Компилятор Inno Setup завершился без ошибок, но выходной файл $setupExe не найден."
            }
        } else {
            Write-Warning "Ошибка компиляции Inno Setup (код возврата: $($p.ExitCode))."
        }
    } else {
        Write-Host "  -> Компилятор Inno Setup 6 (iscc.exe) не найден в системе." -ForegroundColor DarkYellow
        Write-Host "     Для локальной сборки .exe установите Inno Setup 6 (https://jrsoftware.org/isdl.php)." -ForegroundColor DarkYellow
        Write-Host "     На GitHub Actions установщик будет скомпилирован автоматически в релизном пайплайне." -ForegroundColor DarkYellow
    }
}

Write-Host "`n=== Сборка релизного пакета успешно завершена! ===" -ForegroundColor Green
Get-ChildItem -Path $distDir | Select-Object Name, Length, LastWriteTime | Format-Table -AutoSize
