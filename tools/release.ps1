<#
.SYNOPSIS
  Готовый скрипт выпуска нового релиза SW-Specification на GitHub.
  Выполняет:
  1. Проверку состояния git-репозитория
  2. Обновление версии в Directory.Build.props и CHANGELOG.md
  3. Полную сборку, прогон юнит-тестов, упаковку SWSpec_Setup.exe и SWSpec_Update.zip
  4. Коммит релиза, создание тега v<Version> и отправку в GitHub (git push origin main --follow-tags),
     после чего GitHub Actions (.github/workflows/release.yml) автоматически публикует Release с файлами.
  Дополнительно (-UploadDirect) можно загрузить файлы напрямую через GitHub API с помощью $env:GITHUB_TOKEN.

.PARAMETER Version
  Новая версия релиза в формате SemVer (например: 1.0.0-alpha, 1.0.0, 1.0.1). Префикс v можно указывать или опускать.
.PARAMETER Notes
  Краткое описание изменений для CHANGELOG.md и релиза (необязательно).
.PARAMETER SkipTests
  Пропустить прогон юнит-тестов при локальной проверке сборки.
.PARAMETER NoPush
  Не отправлять коммит и тег на GitHub (только обновить версию, собрать пакеты и сделать локальный тег).
.PARAMETER AllowDirty
  Разрешить запуск при наличии незафиксированных изменений (они НЕ коммитятся автоматически, кроме файлов версии/CHANGELOG).
.PARAMETER UploadDirect
  После создания тега и push дополнительно создать/обновить GitHub Release и загрузить артефакты напрямую через REST API (требуется $env:GITHUB_TOKEN или -GitHubToken).
.PARAMETER GitHubToken
  Персональный токен GitHub для -UploadDirect (если не задан $env:GITHUB_TOKEN).

.EXAMPLE
  .\tools\release.ps1 -Version 1.0.1 -Notes "Исправлена синхронизация выносок чертежа"
.EXAMPLE
  .\tools\release.ps1 -Version 1.0.0-alpha -NoPush
#>
param(
    [Parameter(Mandatory = $false)]
    [string]$Version = "",
    [string]$Notes = "",
    [switch]$SkipTests,
    [switch]$NoPush,
    [switch]$AllowDirty,
    [switch]$UploadDirect,
    [string]$GitHubToken = ""
)

$ErrorActionPreference = "Stop"

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$repoRoot  = Split-Path -Parent $scriptDir
Push-Location $repoRoot

try {
    if ([string]::IsNullOrWhiteSpace($Version)) {
        $propsPath = Join-Path $repoRoot "Directory.Build.props"
        [xml]$propsXml = Get-Content -Path $propsPath -Raw -Encoding UTF8
        $suggested = $propsXml.Project.PropertyGroup.InformationalVersion
        $Version = Read-Host "Введите версию релиза SemVer (текущая: $suggested, например 1.0.1 или 1.0.0-alpha)"
    }

    $Version = $Version.Trim().TrimStart('v', 'V')
    if ($Version -notmatch '^(\d+)\.(\d+)\.(\d+)(?:-[0-9A-Za-z.-]+)?$') {
        throw "Некорректная версия '$Version'. Используйте SemVer: например 1.0.0, 1.0.1 или 1.0.0-alpha."
    }

    $numericVersion  = "$($Matches[1]).$($Matches[2]).$($Matches[3])"
    $assemblyVersion = "$numericVersion.0"
    $tagName         = "v$Version"
    $today           = (Get-Date).ToString("yyyy-MM-dd")

    Write-Host "==========================================================" -ForegroundColor Cyan
    Write-Host " SW-Specification: Выпуск релиза $tagName" -ForegroundColor Cyan
    Write-Host "==========================================================" -ForegroundColor Cyan

    # 1. Check git repository & working tree
    $branch = (git rev-parse --abbrev-ref HEAD).Trim()
    if ($branch -ne "main") {
        Write-Warning "Текущая ветка '$branch' отличается от 'main'."
    }

    if (-not $AllowDirty) {
        $dirty = git status --porcelain
        if ($dirty) {
            throw "В рабочем дереве есть незафиксированные изменения. Зафиксируйте их (`git add . && git commit ...`) или передайте -AllowDirty."
        }
    }

    $existingTag = git tag -l $tagName
    if ($existingTag) {
        throw "Тег '$tagName' уже существует в локальном репозитории. Укажите новую версию."
    }

    # 2. Update Directory.Build.props version
    Write-Host "`n[1/5] Обновление версии в Directory.Build.props -> $Version..." -ForegroundColor Yellow
    $propsFile = Join-Path $repoRoot "Directory.Build.props"
    $propsContent = Get-Content -Path $propsFile -Raw -Encoding UTF8
    $propsContent = [regex]::Replace($propsContent, '<Version>[^<]*</Version>', "<Version>$numericVersion</Version>")
    $propsContent = [regex]::Replace($propsContent, '<AssemblyVersion>[^<]*</AssemblyVersion>', "<AssemblyVersion>$assemblyVersion</AssemblyVersion>")
    $propsContent = [regex]::Replace($propsContent, '<FileVersion>[^<]*</FileVersion>', "<FileVersion>$assemblyVersion</FileVersion>")
    $propsContent = [regex]::Replace($propsContent, '<InformationalVersion>[^<]*</InformationalVersion>', "<InformationalVersion>$Version</InformationalVersion>")
    $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
    [System.IO.File]::WriteAllText($propsFile, $propsContent, $utf8NoBom)

    # 3. Update CHANGELOG.md if this version heading isn't present yet
    Write-Host "[2/5] Обновление CHANGELOG.md..." -ForegroundColor Yellow
    $changelogFile = Join-Path $repoRoot "CHANGELOG.md"
    if (Test-Path $changelogFile) {
        $changelog = Get-Content -Path $changelogFile -Raw -Encoding UTF8
        $escapedVer = [regex]::Escape($Version)
        if ($changelog -notmatch "##\s+\[$escapedVer\]") {
            $noteBullet = if ([string]::IsNullOrWhiteSpace($Notes)) { "- Выпуск обновления **SW-Specification $tagName**." } else { "- $Notes" }
            $newSection = "## [$Version] - $today`r`n`r`nВыпуск обновления **SW-Specification $tagName**.`r`n`r`n---`r`n`r`n### Улучшения`r`n`r`n$noteBullet`r`n`r`n---`r`n`r`n"
            if ($changelog -match '##\s+\[Unreleased\]') {
                $changelog = [regex]::Replace(
                    $changelog,
                    '(##\s+\[Unreleased\][\s\S]*?\r?\n---\r?\n\r?\n)',
                    "`$1$newSection",
                    1)
            } else {
                $changelog = $newSection + $changelog
            }
            [System.IO.File]::WriteAllText($changelogFile, $changelog, $utf8NoBom)
        }
    }

    # 4. Build & verify release artifacts BEFORE tagging
    Write-Host "[3/5] Сборка, тестирование и упаковка артефактов..." -ForegroundColor Yellow
    $buildReleaseScript = Join-Path $scriptDir "build_release.ps1"
    $buildParams = @{
        Configuration = "Release"
        Version       = $Version
    }
    if ($SkipTests) {
        $buildParams["SkipTests"] = $true
    }
    & $buildReleaseScript @buildParams
    if ($LASTEXITCODE -ne 0) {
        throw "Сборка релиза завершилась с ошибкой. Тег и push отменены."
    }

    # 5. Commit release metadata & create annotated tag
    Write-Host "`n[4/5] Фиксация версии и создание git-тега $tagName..." -ForegroundColor Yellow
    git add Directory.Build.props CHANGELOG.md
    $staged = git diff --cached --name-only
    if ($staged) {
        git commit -m "chore(release): $tagName"
        if ($LASTEXITCODE -ne 0) { throw "Не удалось создать коммит релиза." }
    }

    $tagMessage = if ([string]::IsNullOrWhiteSpace($Notes)) { "Release $tagName" } else { "Release $tagName - $Notes" }
    git tag -a $tagName -m $tagMessage
    if ($LASTEXITCODE -ne 0) { throw "Не удалось создать тег $tagName." }

    # 6. Push to GitHub
    if ($NoPush) {
        Write-Host "`n[5/5] Режим -NoPush: отправка в GitHub пропущена." -ForegroundColor DarkYellow
        Write-Host "Для публикации вручную выполните:" -ForegroundColor Gray
        Write-Host "  git push origin $branch && git push origin $tagName" -ForegroundColor White
    } else {
        Write-Host "`n[5/5] Отправка изменений и тега на GitHub..." -ForegroundColor Yellow
        git push origin $branch
        if ($LASTEXITCODE -ne 0) { throw "Ошибка git push ветки $branch." }

        git push origin $tagName
        if ($LASTEXITCODE -ne 0) { throw "Ошибка git push тега $tagName." }

        Write-Host "`nТег $tagName отправлен! GitHub Actions запустит сборку и опубликует релиз:" -ForegroundColor Green
        Write-Host "  Actions : https://github.com/DJEscHGL/sw-spec/actions" -ForegroundColor Cyan
        Write-Host "  Releases: https://github.com/DJEscHGL/sw-spec/releases" -ForegroundColor Cyan

        if ($UploadDirect) {
            $token = if (-not [string]::IsNullOrWhiteSpace($GitHubToken)) { $GitHubToken } else { $env:GITHUB_TOKEN }
            if ([string]::IsNullOrWhiteSpace($token)) {
                throw "Для -UploadDirect необходимо задать переменную `$env:GITHUB_TOKEN или параметр -GitHubToken."
            }

            $settingsPath = Join-Path $repoRoot "config\settings.json"
            $settingsJson = Get-Content -Path $settingsPath -Raw -Encoding UTF8 | ConvertFrom-Json
            $owner = $settingsJson.Updates.RepositoryOwner
            $repo  = $settingsJson.Updates.RepositoryName

            $headers = @{
                Authorization = "Bearer $token"
                Accept        = "application/vnd.github+json"
                "User-Agent"  = "SWSpec-Release-Script"
            }

            $bodyObj = @{
                tag_name               = $tagName
                name                   = "SW-Specification $tagName"
                body                   = if ([string]::IsNullOrWhiteSpace($Notes)) { "Релиз SW-Specification $tagName" } else { $Notes }
                draft                  = $false
                prerelease             = $Version.Contains("-")
                generate_release_notes = $true
            } | ConvertTo-Json -Depth 5

            Write-Host "Создание/публикация GitHub Release через API ($owner/$repo)..." -ForegroundColor Yellow
            $releaseResp = Invoke-RestMethod -Uri "https://api.github.com/repos/$owner/$repo/releases" -Method Post -Headers $headers -Body $bodyObj -ContentType "application/json"
            $uploadTemplate = $releaseResp.upload_url -replace '\{\?name,label\}$', ''

            foreach ($fileName in @("SWSpec_Setup.exe", "SWSpec_Update.zip", "SHA256SUMS.txt")) {
                $filePath = Join-Path (Join-Path $repoRoot "dist") $fileName
                if (Test-Path $filePath) {
                    $contentType = if ($fileName -like "*.zip") { "application/zip" } elseif ($fileName -like "*.exe") { "application/vnd.microsoft.portable-executable" } else { "text/plain" }
                    Write-Host "  Загрузка $fileName..." -ForegroundColor Gray
                    Invoke-RestMethod -Uri "$uploadTemplate`?name=$fileName" -Method Post -Headers $headers -InFile $filePath -ContentType $contentType | Out-Null
                }
            }
            Write-Host "Релиз опубликован напрямую: $($releaseResp.html_url)" -ForegroundColor Green
        }
    }
}
finally {
    Pop-Location
}
