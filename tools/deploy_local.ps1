<#
.SYNOPSIS
  Скрипт локального развертывания SW-Specification (1-click local testing).
  - Копирует релизную сборку в C:\Program Files\SWSpec (или %LOCALAPPDATA%\SWSpec)
  - Сохраняет существующие пользовательские профили и настройки пользователя
  - Регистрирует SolidWorks Add-In через SWSpec.App.exe --register-addin
  - Проверяет состояние реестра Windows (HKCU/HKLM) и выводит детальный статус
.PARAMETER TargetDir
  Каталог установки. По умолчанию: C:\Program Files\SWSpec (при правах администратора)
  или $env:LOCALAPPDATA\SWSpec (в пользовательском режиме).
.PARAMETER Unregister
  Разрегистрировать надстройку в реестре и завершить работу.
.PARAMETER Launch
  Запустить приложение SW-Specification после завершения развертывания.
#>
param(
    [string]$TargetDir,
    [switch]$Unregister,
    [switch]$Launch
)

$ErrorActionPreference = "Stop"

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$repoRoot  = Split-Path -Parent $scriptDir
$pubDir    = Join-Path $repoRoot "publish"

$isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)

if (-not $TargetDir) {
    if ($isAdmin) {
        $TargetDir = "C:\Program Files\SWSpec"
    } else {
        $TargetDir = Join-Path $env:LOCALAPPDATA "SWSpec"
    }
}

Write-Host "==========================================================" -ForegroundColor Cyan
Write-Host " SW-Specification: Локальное развертывание и тестирование" -ForegroundColor Cyan
Write-Host " Каталог назначения: $TargetDir" -ForegroundColor Cyan
Write-Host " Режим прав: $(if ($isAdmin) { 'Администратор (HKLM/HKCU)' } else { 'Пользователь (HKCU)' })" -ForegroundColor Cyan
Write-Host "==========================================================" -ForegroundColor Cyan

$targetAppExe = Join-Path $TargetDir "SWSpec.App.exe"

# Handle Unregister action
if ($Unregister) {
    Write-Host "`nУдаление регистрации надстройки SolidWorks..." -ForegroundColor Yellow
    if (Test-Path $targetAppExe) {
        $p = Start-Process -FilePath $targetAppExe -ArgumentList "--unregister-addin" -Wait -PassThru -NoNewWindow
        Write-Host "Процесс завершился с кодом: $($p.ExitCode)" -ForegroundColor Gray
    } else {
        Write-Warning "Файл $targetAppExe не найден. Попытка прямой очистки реестра..."
        $addinGuid = "4F8F0A2B-3B2C-4E7E-8D2A-9A2E8B3F4A10"
        Remove-Item -Path "HKCU:\Software\SolidWorks\AddIns\{$addinGuid}" -Recurse -Force -ErrorAction SilentlyContinue
        Remove-Item -Path "HKCU:\Software\Classes\CLSID\{$addinGuid}" -Recurse -Force -ErrorAction SilentlyContinue
    }
    Write-Host "Надстройка разрегистрирована." -ForegroundColor Green
    return
}

# 1. Check or build publish package
if (-not (Test-Path (Join-Path $pubDir "SWSpec.App.exe"))) {
    Write-Host "`nРелизная сборка не найдена в $pubDir. Запуск быстрой сборки..." -ForegroundColor Yellow
    $buildScript = Join-Path $scriptDir "build_release.ps1"
    & $buildScript -SkipTests -SkipInstaller
    if ($LASTEXITCODE -ne 0) { throw "Ошибка при сборке проекта." }
}

# 2. Prepare target directory while preserving existing user data
Write-Host "`n[1/4] Копирование файлов в целевой каталог..." -ForegroundColor Yellow
New-Item -ItemType Directory -Path $TargetDir -Force | Out-Null

# Backup existing user settings and custom profiles if present in target
$tempBackup = Join-Path $env:TEMP "SWSpec_Deploy_Backup_$(Get-Random)"
$targetConfig = Join-Path $TargetDir "config"
$targetUserSettings = Join-Path $targetConfig "user_settings.json"
$targetProfiles = Join-Path $targetConfig "profiles"

$hasUserSettings = Test-Path $targetUserSettings
$hasProfiles = Test-Path $targetProfiles

if ($hasUserSettings -or $hasProfiles) {
    New-Item -ItemType Directory -Path $tempBackup -Force | Out-Null
    if ($hasUserSettings) {
        Copy-Item -Path $targetUserSettings -Destination (Join-Path $tempBackup "user_settings.json") -Force
    }
    if ($hasProfiles) {
        Copy-Item -Path $targetProfiles -Destination (Join-Path $tempBackup "profiles") -Recurse -Force
    }
}

# Copy all files from publish
Copy-Item -Path "$pubDir\*" -Destination $TargetDir -Recurse -Force

# Restore user settings and custom profiles
if (Test-Path $tempBackup) {
    if ($hasUserSettings) {
        Copy-Item -Path (Join-Path $tempBackup "user_settings.json") -Destination $targetUserSettings -Force
        Write-Host "  -> Существующий user_settings.json сохранен без изменений." -ForegroundColor Green
    }
    if ($hasProfiles) {
        Copy-Item -Path (Join-Path $tempBackup "profiles\*") -Destination $targetProfiles -Recurse -Force
        Write-Host "  -> Существующие пользовательские профили сохранены." -ForegroundColor Green
    }
    Remove-Item -Path $tempBackup -Recurse -Force -ErrorAction SilentlyContinue
}

# 3. Register SolidWorks Add-In
Write-Host "`n[2/4] Регистрация надстройки SolidWorks..." -ForegroundColor Yellow
$proc = Start-Process -FilePath $targetAppExe -ArgumentList "--register-addin" -Wait -PassThru -NoNewWindow
if ($proc.ExitCode -eq 0) {
    Write-Host "  -> Команда регистрации завершена успешно (код: 0)." -ForegroundColor Green
} else {
    Write-Warning "Команда регистрации возвратила код ошибки: $($proc.ExitCode)"
}

# 4. Verify Registry Keys
Write-Host "`n[3/4] Проверка состояния реестра SolidWorks Add-In..." -ForegroundColor Yellow
$guid = "4F8F0A2B-3B2C-4E7E-8D2A-9A2E8B3F4A10"
$hkcuSwKey   = "HKCU:\Software\SolidWorks\AddIns\{$guid}"
$hkcuStartup = "HKCU:\Software\SolidWorks\AddInsStartup\{$guid}"
$hkcuClsid   = "HKCU:\Software\Classes\CLSID\{$guid}\InprocServer32"

$regOk = $true

if (Test-Path $hkcuSwKey) {
    $title = (Get-ItemProperty -Path $hkcuSwKey -Name "Title" -ErrorAction SilentlyContinue).Title
    $desc  = (Get-ItemProperty -Path $hkcuSwKey -Name "Description" -ErrorAction SilentlyContinue).Description
    $def   = (Get-ItemProperty -Path $hkcuSwKey -Name "Default" -ErrorAction SilentlyContinue).Default
    Write-Host "  [OK] Запись надстройки: $title | $desc (Default=$def)" -ForegroundColor Green
} else {
    Write-Host "  [FAIL] Отсутствует ключ $hkcuSwKey" -ForegroundColor Red
    $regOk = $false
}

if (Test-Path $hkcuClsid) {
    $dll = (Get-ItemProperty -Path $hkcuClsid -Name "(default)" -ErrorAction SilentlyContinue)."(default)"
    $tm  = (Get-ItemProperty -Path $hkcuClsid -Name "ThreadingModel" -ErrorAction SilentlyContinue).ThreadingModel
    Write-Host "  [OK] COM InprocServer32: $dll (ThreadingModel=$tm)" -ForegroundColor Green
    if (Test-Path $dll) {
        Write-Host "  [OK] DLL-файл физически существует на диске." -ForegroundColor Green
    } else {
        Write-Warning "DLL-файл не найден по зарегистрированному пути: $dll"
        $regOk = $false
    }
} else {
    Write-Host "  [FAIL] Отсутствует COM-регистрация CLSID в реестре" -ForegroundColor Red
    $regOk = $false
}

# 5. Summary
Write-Host "`n[4/4] Итоги локального развертывания..." -ForegroundColor Yellow
if ($regOk) {
    Write-Host "SW-Specification успешно развернут и зарегистрирован в SolidWorks 2020-2026+!" -ForegroundColor Green
    Write-Host "При следующем запуске SolidWorks надстройка 'SW-Specification' появится в списке Добавлений." -ForegroundColor Gray
} else {
    Write-Warning "Обнаружены замечания в состоянии реестра. Проверьте права доступа."
}

if ($Launch) {
    Write-Host "`nЗапуск SWSpec.App.exe..." -ForegroundColor Cyan
    Start-Process -FilePath $targetAppExe
}
