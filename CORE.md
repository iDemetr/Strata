GitHub Copilot

Ниже — предложенная модульная архитектура приложения (иерархия модулей + короткое описание ответственности и зависимостей). Без кода — только структура и поведение.

1. Core (домен)
- Назначение: централизованные доменные модели и контракты.
- Содержит:
  - `App` / `AppMetadata` (имя, company, aliases, score, provenance, timestamps, набор путей/типов `TypeDir`)
  - `TypeDir`, `SignalType`, `ScanResult`, `Candidate`
  - Интерфейсы: `ISource`, `IParser`, `IScorer`, `IRepository`
- Зависимости: ни от кого (наиболее низкий уровень).

2. Config и Policy
- Назначение: управление путями, правилами, политиками сканирования и user preferences.
- Содержит:
  - `ConfigManager` (чтение/запись config)
  - `SystemVariables` (парсер env vars)
  - `ScanPolicy` (maxDepth, excludedDirs, IO throttle, concurrency limits, schedule)
- Зависимости: на Core.

3. Sources (источники сигналов)
- Назначение: адаптеры для внешних источников данных, формирующие кандидатов.
- Компоненты:
  - `RegistrySource` (HKLM/HKCU Uninstall, AppPaths, сервисы)
  - `StartMenuSource` (.lnk парсер per-user/all-users)
  - `FileSystemSource` (top-level Program Files, WindowsApps, ProgramData, user profiles)
  - `PathEnvSource` (PATH entries)
  - `PackageManagerSource` (winget, msix — опционально)
- Контракт: каждый `ISource` возвращает поток `Candidate`/`ScanHints`.
- Зависимости: Config, Core, Utilities IO helpers.

4. Scanner / Pipeline
- Назначение: оркестрация сканирования (seed → probe → scoring → deep scan → persist).
- Компоненты:
  - `ScanCoordinator` (управляет этапами, CancellationToken, прогресс)
  - `Seeder` (быстрый сбор seed-signals из Sources)
  - `ProbeWorker` (light probe — проверка наличия exe, .lnk, manifest)
  - `Scorer` (реализует heuristics — суммирует очки по признакам)
  - `DeepScanner` (рекурсивный, детальный сбор для подтверждённых кандидатов)
  - `ScanScheduler` (планировщик full/partial сканов, ночные задания)
- Зависимости: Sources, Parsers, Scorer, Repository, Config, Services (logging, telemetry).

5. Parsers / Analyzers
- Назначение: извлечение семантики из файлов и путей.
- Компоненты:
  - `ABS_RepoParser` и реализация `WindowsAppsParser`, `DefaultParser` (разбор имён папок)
  - `PEAnalyzer` (FileVersionInfo, ProductName, CompanyName, hashes)
  - `ShortcutAnalyzer` (.lnk разрешение на exe путь)
  - `ManifestParser` (MSI, UWP/Appx manifests, installer metadata)
- Контракт: парсер принимает `path`/file и отдаёт `Signal`/`Metadata`.
- Зависимости: Core, Utilities.

6. Heuristics / Scoring
- Назначение: правила оценки принадлежности папки приложению.
- Содержит:
  - Набор правил (registry hit, startmenu link, PE ProductName, contains Logs/Cache, size thresholds, recent activity)
  - Конфигурируемые веса и пороги
  - Экспорт score и категории: `Accepted`, `Suspect`, `Ignored`
- Зависимости: Core, Parsers, Config.

7. Persistence / Index
- Назначение: хранение результатов, provenance, кеш для инкрементальных сканов.
- Компоненты:
  - `IRepository` + реализации: `SqliteRepository` (рекомендуемо), `FileCache`
  - Модели индекса: apps, files, signals, scanSessions
  - API для изменений, diffs, rollback
- Зависимости: Core, Scanner, Services.

8. Watcher / Incremental update
- Назначение: реагирование на изменения в режиме реального времени и частичные обновления.
- Компоненты:
  - `FSWatcher` (FileSystemWatcher + safe enumerator)
  - `RegistryWatcher`
  - `ChangeProcessor` (быстрый probe+rescore affected candidates)
- Политики debounce, backoff.
- Зависимости: Scanner, Persistence, Config.

9. Infrastructure / Services
- Назначение: вспомогательные сервисы приложения.
- Компоненты:
  - `TaskManager` (управление concurrency, throttling)
  - `Logging` (structured logs, file + console)
  - `Telemetry` / `Metrics`
  - `Security` (правильная обработка привилегий, elevation)
  - `PermissionHandler` (обработка UnauthorizedAccess)
- Зависимости: используются всеми модулями.

10. Utilities / Helpers
- Назначение: общие утилиты.
- Компоненты:
  - `SafeDirectoryEnumerator` (skip reparse points, handle exceptions)
  - `IOHelpers`, `PathNormalization`, `Hashing`, `TimeUtils`
- Зависимости: общедоступны.

11. API / UI Layer
- Назначение: доступ к данным для пользователя/других процессов.
- Варианты:
  - CLI (консольные команды для запуска сканов, получения отчётов)
  - Optional REST API (локальный сервер для GUI)
  - GUI (desktop) — отдельный потребитель API
  - `Export/Report` (CSV, JSON)
- Зависимости: Core, Persistence, Scanner, Services.

12. Plugins / Extensibility
- Назначение: возможность добавлять парсеры/источники/правила без изменения ядра.
- Контракты: `IParser`, `ISource`, `IScorer` как плагины.
- Зависимости: Core, Infrastructure.

13. Tests и TestHarness
- Unit tests: парсеры, scorer, utils.
- Integration tests: репозитории, mock sources, FS scenarios.
- End-to-end: симуляция полного пайплайна на контролируемых данных.

Рабочий поток (high-level pipeline)
1. Инициализация: загрузка `Config`, открытие `Repository`, запуск `ScanCoordinator`.
2. Seed scan (fast): `Seeder` запускает `Sources` высокого доверия (Registry, StartMenu, Program Files, WindowsApps).
3. Probe: для кандидатов запускается `ProbeWorker` → `Parsers` → собираются признаки.
4. Scoring: `Scorer` вычисляет score → классификация (Accept/Suspect/Ignore).
5. Deep scan: для Accept и Suspect — `DeepScanner` собирает полные метаданные, хэши, размеры.
6. Persist: результаты сохраняются в `Repository` с provenance и scanSession.
7. Watcher: фоновые FileSystem/Registry watcher-ы триггерят инкрементальные обновления.
8. Full-disk: выполняется только по расписанию/по запросу (низкий приоритет IO, throttle).
9. UI/API: предоставляет отчёты, ручную верификацию и управление исключениями.

Ключевые архитектурные принципы и рекомендации
- Слойность: Core без зависимостей; остальные слои построены вокруг него.
- Контракты/интерфейсы: вся функциональность тестируема и расширяема через интерфейсы.
- Инкрементальность: сохранять provenance и поддерживать быстрые обновления.
- Политика сканирования: seed-first, probe, score, deep-scan-only-for-confirmed.
- Безопасность и устойчивость: не заходить в junctions без контроля, аккуратно обрабатывать права и исключения.
- Конфигурируемая heuristics: веса/пороги настраиваемы, плагин для правил.

Если нужно, могу дать:
- диаграмму модулей (UML) в тексте или
- файл README с описанием API/контрактов,
- или перейти к созданию пустого каркаса проектов/файлов (sln/проект/директории) в репозитории. Что предпочитаешь дальше?