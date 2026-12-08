<div align="center">

<img src="src/SWSpec.UI/Assets/Icons/SWSpec.png" alt="SW-Specification" width="84" />

# SW-Specification

**Нативный программный комплекс для автоматизированного создания, редактирования и оформления спецификаций по ГОСТ 2.106-96 в среде SolidWorks.**

[![.NET](https://img.shields.io/badge/.NET-11.0-512BD4?logo=dotnet&logoColor=white)](https://dotnet.microsoft.com/)
[![Platform](https://img.shields.io/badge/Windows-10%20%2F%2011%20x64-0078D6?logo=windows&logoColor=white)](#системные-требования)
[![SolidWorks](https://img.shields.io/badge/SolidWorks-2020%20SP5%20--%202026%2B-E1251B)](#интеграция-с-solidworks)
[![CI](https://github.com/DJEscHGL/sw-spec/actions/workflows/ci.yml/badge.svg)](https://github.com/DJEscHGL/sw-spec/actions/workflows/ci.yml)
[![Release](https://github.com/DJEscHGL/sw-spec/actions/workflows/release.yml/badge.svg)](https://github.com/DJEscHGL/sw-spec/actions/workflows/release.yml)
[![License: MIT](https://img.shields.io/badge/License-MIT-green.svg)](LICENSE)

</div>

---

## Возможности

- **Нативное WPF-приложение на .NET 11 (`SWSpec.exe`)** — быстрый запуск и плавный табличный редактор без сторонних оболочек.
- **Интеграция с SolidWorks 2020 SP5.0–2026+ (`SWSpec.AddIn.dll`)** — скоростной обмен данными по Named Pipe IPC (`CadPipeClient`), чтение 1-го уровня сборки, крепежа Toolbox и исполнений (конфигураций), а также синхронизация позиций и выносок на чертежах `.SLDDRW`.
- **Оформление по ЕСКД (ГОСТ 2.106-96 и ГОСТ 2.104-2006):**
  - автоматическая классификация по 8 стандартным разделам, сортировка, нумерация с резервами и автоперенос строк по ширине граф;
  - единичные и групповые спецификации, блокировка строк (`🔒`) от перезаписи при Smart Merge;
  - чисто векторный предпросмотр листов 1:1 со встроенным шрифтом `ГОСТ тип А` и экспорт в PDF (`tools/export_pdf.py`).
- **Принцип White-Label и собственный формат `.swspec` v2.0** — все правила, материалы, переводы (`ru-RU`/`en-US`) и профили основной надписи вынесены в открытый JSON (`config/`) без зашитых реквизитов.
- **Автообновление через GitHub Releases (`SWSpec.Updater.exe`)** — проверка новых версий в фоне и по кнопке, загрузка `SWSpec_Update.zip`, бэкап, сохранение пользовательских профилей, перерегистрация надстройки и автозапуск.
- **Однофайловый GUI-инсталлятор (`SWSpec_Setup.exe`)** — установка в 1 клик с установкой шрифта ГОСТ, ассоциацией `.swspec` и регистрацией надстройки в SolidWorks.

---

## Установка и обновление

### Для пользователей

1. Скачайте актуальный `SWSpec_Setup.exe` со страницы [Releases](https://github.com/DJEscHGL/sw-spec/releases).
2. Запустите установщик и выберите каталог установки (доступна и тихая установка: `SWSpec_Setup.exe /s /dir="C:\Program Files\SWSpec"`).
3. Новые версии программа отслеживает автоматически через GitHub Releases API (уведомление в главном окне и кнопка проверки в разделе **Настройки → Обновления**).

> [!TIP]
> Если репозиторий используется в закрытом контуре (Private), токен чтения (`Contents: read`) можно указать в `Updates.GitHubToken` файла [config/settings.json](config/settings.json) или через переменную окружения `SWSPEC_GITHUB_TOKEN`.

---

## Интеграция с SolidWorks

После установки в меню SolidWorks появляется пункт **Инструменты → SW-Спецификация**:

| Команда | Назначение |
| :--- | :--- |
| **Редактировать спецификацию...** | Открывает/создаёт `.swspec` рядом со сборкой и синхронизирует дерево компонентов |
| **Обновить позиции в чертеже** | Расставляет и обновляет позиционные выноски на открытом или связанном `.SLDDRW` |
| **Настройки...** | Выбор темы (`Dark`/`Light`), языка (`ru-RU`/`en-US`), профиля штампа и проверка обновлений |

---

## Структура репозитория

```text
sw-spec/
├── .github/workflows/       # CI (сборка и тесты) и Release (публикация релизов на GitHub)
├── config/                  # Настройки, маппинги свойств, материалы, i18n, профили штампа
├── docs/                    # Документация формата .swspec v2.0
├── examples/                # Демонстрационная спецификация (используется и в тестах)
├── installer/Native/        # Исходники нативного GUI-инсталлятора, деинсталлятора и Add-In (.NET 4.8)
├── schemas/                 # JSON Schema для файлов .swspec
├── src/
│   ├── SWSpec.Core/         # Бизнес-логика ЕСКД, пагинация, сериализация, UpdateCheckerService
│   ├── SWSpec.SolidWorks/   # COM Interop 2020–2026+, Named Pipe IPC, обновление выносок
│   ├── SWSpec.UI/           # Темы, векторный рендерер 1:1, шрифт ГОСТ, ViewModel и диалоги
│   ├── SWSpec.App/          # Настольное WPF-приложение SWSpec.exe (.NET 11)
│   ├── SWSpec.AddIn/        # COM-надстройка для интеграции с SolidWorks
│   └── SWSpec.Updater/      # Автономный установщик обновлений SWSpec.Updater.exe
├── templates/               # Форматки листов и размеры граф
├── tests/                   # Модульные и интеграционные тесты (xUnit + FluentAssertions)
└── tools/                   # Скрипты сборки релиза, выпуска на GitHub и экспорта PDF
```

---

## Системные требования

- **ОС:** Windows 10 / Windows 11 (x64)
- **Среда выполнения:** .NET 11 Desktop Runtime (x64)
- **САПР:** SolidWorks 2020 SP5.0 – 2026+ *(опционально — редактор запускается и автономно)*
- **Для сборки из исходников:** .NET 11 SDK (`11.0.100+`), PowerShell 5.1+, .NET Framework 4.8 (`csc.exe` входит в Windows)

---

## Сборка, тесты и выпуск релизов

### Локальная сборка и прогон тестов

```powershell
dotnet restore SWSpec.sln
dotnet build SWSpec.sln -c Release --no-restore
dotnet test SWSpec.sln -c Release --no-build
```

### Сборка установщика `SWSpec_Setup.exe` и пакета `SWSpec_Update.zip`

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\tools\build_release.ps1
```

Готовые артефакты (`SWSpec_Setup.exe`, `SWSpec_Update.zip`, `SHA256SUMS.txt`) появятся в папке `dist/`.

### Выпуск нового релиза на GitHub (одной командой)

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\tools\release.ps1 -Version 1.0.1-alpha -Notes "Описание изменений"
```

Скрипт [tools/release.ps1](tools/release.ps1) обновляет версию в [Directory.Build.props](Directory.Build.props) и [CHANGELOG.md](CHANGELOG.md), прогоняет полную сборку и юнит-тесты, создаёт тег `v1.0.1-alpha` и отправляет изменения на GitHub, где workflow [release.yml](.github/workflows/release.yml) автоматически публикует GitHub Release.

---

## Дополнительная документация

- [CHANGELOG.md](CHANGELOG.md) — история изменений по версиям
- [docs/FILE_FORMAT.md](docs/FILE_FORMAT.md) — спецификация открытого формата `.swspec` v2.0
- [LICENSE](LICENSE) — лицензия MIT
