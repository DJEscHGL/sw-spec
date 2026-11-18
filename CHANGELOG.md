# Changelog

Все заметные изменения в проекте **SW-Specification** документируются в данном файле.

Формат основан на принципах [Keep a Changelog](https://keepachangelog.com/ru/1.0.0/),
и проект следует правилам семантического версионирования [Semantic Versioning](https://semver.org/lang/ru/).

---

## [Unreleased]

### Planned
- Реализация структур данных `SpecificationDocument`, `SpecificationSection`, `SpecificationRow` в `SWSpec.Core`.
- Алгоритмы распределения компонентов по 8 разделам ГОСТ 2.106.
- Двунаправленный адаптер для взаимодействия с SolidWorks API 2020-2026+.
- Векторный рендерер листов спецификации 1:1 на базе WPF.
- Механизм регистрации надстройки `SWSpec.AddIn`.

---

## [0.1.0-alpha] - 2026-11-17

### Added
- Инициализация базовой структуры репозитория.
- Настройка конфигурации сборки решения `Directory.Build.props` под .NET 8 (C# 12, `net8.0-windows`).
- Файл решения `SWSpec.sln` с объединением модулей Core, SolidWorks, UI, App, AddIn и Tests.
- Конфигурация единого стиля форматирования кода `.editorconfig`.
- Строгие правила игнорирования временных файлов сборки и САПР в `.gitignore`.
- Настройка базового пайплайна непрерывной интеграции GitHub Actions (`.github/workflows/ci.yml`).
- Лицензия проекта (MIT) и базовая техническая документация в `README.md`.
