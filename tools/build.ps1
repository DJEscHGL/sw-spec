<#
.SYNOPSIS
  Автоматизированный скрипт сборки и тестирования решения SW-Specification.
.PARAMETER Configuration
  Конфигурация сборки (Debug или Release). По умолчанию: Release.
#>
param(
    [string]$Configuration = "Release"
)

$ErrorActionPreference = "Stop"

Write-Host "=== Запуск сборки SW-Specification ($Configuration) ===" -ForegroundColor Cyan

$solutionFile = Join-Path $PSScriptRoot "..\SWSpec.sln"

Write-Host "1. Восстановление зависимостей NuGet..." -ForegroundColor Yellow
dotnet restore $solutionFile

Write-Host "2. Сборка решения..." -ForegroundColor Yellow
dotnet build $solutionFile --configuration $Configuration --no-restore

Write-Host "3. Прогон модульных тестов..." -ForegroundColor Yellow
dotnet test $solutionFile --configuration $Configuration --no-build --verbosity normal

Write-Host "=== Сборка и тестирование успешно завершены! ===" -ForegroundColor Green
