# Архитектура `Strata CORE`

> **Архив.** Здесь описано устройство раннего прототипа. Названия и поведение отдельных компонентов могли измениться. Актуальная структура проекта и команды запуска приведены в [README](../../README.md).

## 1. Назначение проекта

`Strata CORE` — экспериментальное ядро для обнаружения установленного ПО и связанных с ним артефактов в Windows-файловой системе. Проект пытается не просто найти директории с бинарниками, а собрать доменную модель приложения:

- `Namespace` — вендор или домен продукта.
- `Product` — конкретный продукт.
- `Release` — версия и канал поставки.
- `Artifact` — физический артефакт в системе: install-dir, data-dir, config-dir, cache и т.д.
- `Component` — вспомогательная сущность: updater, installer, SDK, uninstaller.

Текущий фокус реализации — файловая система и семантический разбор путей. Реестр, persistence и real-time watcher пока не являются рабочей частью pipeline, хотя точки расширения под них уже заложены.

## 2. Цели и границы текущей реализации

### Основные цели

- находить install-директории приложений и игр в стандартных и пользовательских репозиториях;
- распознавать служебные и data-директории в `AppData` и `ProgramData`;
- классифицировать найденный путь по типу артефакта и типу сущности;
- строить устойчивую внутреннюю иерархию `Namespace -> Product -> Release -> Artifact -> Component`;
- аккуратно привязывать недетектированные пути к уже найденным сущностям, не создавая лишних дублей.

### Что реально реализовано сейчас

- сбор корней сканирования из system environment и пользовательского `Config`;
- файловое сканирование репозиториев;
- rule-based detection engine с приоритетами, threshold и weighted-score;
- path topology analyzer и специальные парсеры для детерминированных репозиториев;
- сборка доменной модели в `AppLibrary`;
- lazy indexing содержимого подтвержденных артефактов.

### Что пока является заделом

- `RegistryScaner` существует, но не реализован;
- `SystemWatcher` по названию является оркестратором full refresh, а не watcher реального времени;
- `SystemStat` пока пустой;
- постоянное хранилище, diff-сканирование, сериализация и API-слой отсутствуют.

## 3. Архитектурные принципы

### 3.1. Filesystem-first

Главный источник истины в текущей версии — структура директорий и их содержимое. В отличие от старой архитектурной версии, многоканальная агрегация из реестра и shell sources пока не участвует в scoring.

### 3.2. Two-step understanding

Проект разделяет две задачи:

- сначала понять, что за сущность лежит в директории;
- потом понять, как встроить эту директорию в доменную иерархию приложения.

Этим объясняется разделение на `Detectors` и `TopologyAnalyzer + AppBuilder`.

### 3.3. Deterministic over heuristic when possible

Если структура репозитория формализована, используется специализированный парсер:

- `WindowsAppsParser`;
- `ScoopParser`.

Во всех остальных случаях включается эвристический `DefaultParser`, который анализирует относительный путь по сегментам.

### 3.4. Graceful degradation

Если путь не удаётся собрать в полную цепочку `Namespace -> Product -> Release`, система деградирует вниз по иерархии, но не теряет артефакт:

- `ReleaseArtifact`, если известен релиз;
- `ProductArtifact`, если релиз не установлен;
- `NSArtifact`, если есть только namespace;
- `remains`, если не установлен даже namespace.

### 3.5. Fail-soft scanning

Ошибки доступа при обходе директории не считаются фатальными. Сканер старается продолжить обход и пропустить проблемный узел.

### 3.6. Lazy deepening

Глубина сканирования ограничена конфигом:

- `Config.MaxScanDepth` для рекурсивного поиска кандидатов;
- `Config.MaxAppIndexerDepth` для индексации уже подтвержденных артефактов.

Это позволяет сначала детектировать сущности дешево, а детали собирать только после подтверждения.

## 4. Общая схема

```mermaid
flowchart LR
    A["Program.cs"] --> B["Config + SystemEnvairment"]
    B --> C["SystemWatcher.Refresh()"]
    C --> D["SourceAggregation"]
    D --> E["FileSystemScanner"]
    E --> F["DetectionEngine"]
    F --> G["DetectionResult / notDetected"]
    G --> H["AppBuilder.Build()"]
    G --> I["AppBuilder.Bonding()"]
    H --> J["AppLibrary"]
    I --> J
    H --> K["AppIndexer.BuildLazyIndex()"]
```

## 5. Модульная архитектура

### 5.1. Entry Point

Файлы:

- [Program.cs](../../src/Strata.Cli/Program.cs)

Ответственность:

- создает `Config`;
- добавляет пользовательские пути;
- создает `SystemEnvairment`;
- запускает `SystemWatcher.Refresh()`.

Зависимости:

- `Config`;
- `SystemEnvairment`;
- `SystemWatcher`.

Замечание:

`Program.cs` сейчас содержит и тестовые блоки для regex/version parsing. Это удобный research entrypoint, но не production bootstrap.

### 5.2. Config & Environment

Файлы:

- [Config.cs](../../src/Strata.Core/Configuration/Config.cs)
- [SystemEnvironment.cs](../../src/Strata.Core/SystemWatcher/SystemEnvironment.cs)

Ответственность:

- хранение пользовательских путей по типам источников;
- извлечение стандартных Windows-путей из environment variables;
- формирование списков корней для install-репозиториев и `AppData`;
- получение сведений о дисках и архитектуре ОС.

Ключевые сущности:

- `ESourceType`;
- `Config`;
- `SystemEnvairment`;
- `SystemVariables`.

Зависимости:

- системное окружение Windows;
- `Environment.GetEnvironmentVariables`;
- `DriveInfo`;
- `RuntimeInformation`.

### 5.3. Orchestration

Файлы:

- [SystemWatcher.cs](../../src/Strata.Core/SystemWatcher/SystemWatcher.cs)
- [SourceAggregation.cs](../../src/Strata.Core/SystemWatcher/SourceAggregation.cs)

Ответственность:

- orchestration одного полного прохода;
- разделение scan roots на install-sources и appdata-sources;
- вызов фаз `scan -> build -> bonding -> data scan`.

Ключевые зависимости:

- `FileSystemScanner`;
- `AppBuilder`;
- `AppIndexer`;
- `AppLibrary`;
- `SystemStat`.

Важно:

Класс `SystemWatcher` не подписывается на FS events. Его роль сейчас ближе к `ScanCoordinator`.

### 5.4. Scanners

Файлы:

- [FileSystemScanner.cs](../../src/Strata.Core/Logic/Scanners/FSScanner/FileSystemScanner.cs)
- `ScannerBase.cs`
- `ScannerFactory.cs`
- [RegistryScanner.cs](../../src/Strata.Core/Logic/Scanners/RegistryScanner.cs)

Ответственность:

- обход репозиториев;
- выбор специализированного сканера под корень;
- сбор `DirectoryEvidence` для последующей детекции;
- рекурсивный спуск только в те ветви, которые не были детектированы на текущем уровне.

Реализованные сканеры:

- `WindowsAppsScanner` — top-level scan для `WindowsApps` и родственных каталогов;
- `SourceScanner` — общий сканер обычных репозиториев.

Паттерн работы:

- `ScannerFactory.Get(path)` выбирает обработчик;
- `scanner.Scan(path)` отдает дочерние директории;
- для каждой директории собирается `DirectoryEvidence`;
- затем evidence передается в `DetectionEngine`.

Ограничения:

- реестр пока не участвует в pipeline;
- обход строится вокруг директорий, не файлов;
- recursion bounded по `Config.MaxScanDepth`.

### 5.5. Detection Engine

Файлы:

- [Interfaces.cs](../../src/Strata.Core/Logic/Detectors/Interfaces.cs)
- [DetectionEngine.cs](../../src/Strata.Core/Logic/Detectors/DetectionEngine.cs)
- [DetectionRules.cs](../../src/Strata.Core/Configuration/DetectionRules.cs)
- [EntityRules.cs](../../src/Strata.Core/Logic/Detectors/Rules/EntityRules.cs)
- [RuleNodes.cs](../../src/Strata.Core/Logic/Detectors/Rules/RuleNodes.cs)

Ответственность:

- rule-based классификация директории;
- нормализация скора;
- разрешение конфликтов между несколькими сработавшими детекторами.

Ключевые модели:

- `DirectoryEvidence`;
- `RuleContext`;
- `DetectionResult`;
- `TypeDetection`;
- `ExecutionPhase`.

#### Категории детекции

Install / application layer:

- `Application`
- `Installation`
- `SDK`
- `Installer`
- `Uninstaller`
- `Updaters`

Artifact / data layer:

- `Data`
- `UserData`
- `Config`
- `Binaries`
- `Executers`
- `Cache`
- `Package`
- `Logs`
- `Salt`
- `Temp`

Auxiliary topology tokens:

- `Version`
- `Branch`
- `Arch`
- `Repos`
- `Unknow`

### 5.6. Topology Analyzer & Tokenizers

Файлы:

- [ArtifactDescriptor.cs](../../src/Strata.Core/Logic/TopologyAnalyzer/ArtifactDescriptor.cs)
- [PathTopologyAnalyzer.cs](../../src/Strata.Core/Logic/TopologyAnalyzer/PathTopologyAnalyzer.cs)
- [PathAtom.cs](../../src/Strata.Core/Logic/PathTokenizers/PathAtom.cs)
- [SegmentTokenizer.cs](../../src/Strata.Core/Logic/PathTokenizers/SegmentTokenizer.cs)
- [WindowsAppRx.cs](../../src/Strata.Core/Logic/PathTokenizers/WindowsAppRx.cs)
- [Helpers.cs](../../src/Strata.Core/Helpers/Helpers.cs)

Ответственность:

- разбор сегментов пути на семантические атомы;
- выделение имени, версии, канала и архитектуры;
- сбор из них упорядоченной цепочки `ArtifactDescriptor`.

Ключевая идея:

детекция говорит, что за сущность найдена, а topology analyzer говорит, как именно она должна быть встроена в доменную модель.

Атомы пути:

- `Name`
- `Version`
- `Channel`
- `Arch`

Специализация:

- `WindowasAppTokenizer` использует regex-структуру `Publisher.Name.Channel_Version_Arch__hash`;
- `SegmentTokenizer` применяет общие regex-эвристики к обычным сегментам пути.

### 5.7. App Signature Parsers

Файлы:

- [AppSignatureParsers.cs](../../src/Strata.Core/Logic/AppAssembler/Helpers/AppSignatureParsers.cs)

Ответственность:

- выбирать лучший parser для конкретного `DirectoryEvidence`;
- возвращать цепочку `ArtifactDescriptor`;
- помечать источник как deterministic или heuristic.

Реализации:

- `WindowsAppsParser`;
- `ScoopParser`;
- `DefaultParser`.

Это важный boundary между физическим путем и доменной сборкой. Парсер не создает `Namespace` или `Product` напрямую; он возвращает только descriptors.

### 5.8. Application Assembly

Файлы:

- [AppBuilder.cs](../../src/Strata.Core/Logic/AppAssembler/AppBuilder.cs)
- `AppBuildingState.cs`
- [AppEntityBuilders.cs](../../src/Strata.Core/Logic/AppAssembler/Helpers/AppEntityBuilders.cs)
- `DetectionIntent.cs`
- [TypeDetectionConverter.cs](../../src/Strata.Core/Configuration/TypeDetectionConverter.cs)
- [Interfaces.cs](../../src/Strata.Core/Library/Interfaces.cs)
- [AppLibrary.cs](../../src/Strata.Core/Library/AppLibrary.cs)

Ответственность:

- преобразование `DetectionResult` в доменную модель;
- поддержка режимов `Full`, `AttachOnly`, `CreateGhost`;
- деградация сущности при неполной информации;
- привязка нераспознанных путей к уже существующим namespace/product.

Хранилище в памяти:

- `AppLibrary` держит словари `Namespace`, `Product`, `Release`, `Artifact`.

Ключевой инвариант:

`AppBuilder` не строит модель напрямую из string path. Сначала путь проходит через parser и превращается в ordered chain descriptors, затем эта цепочка исполняется state machine.

### 5.9. Indexing

Файлы:

- [Indexer.cs](../../src/Strata.Core/Logic/Indexer/Indexer.cs)
- [Interfaces.cs](../../src/Strata.Core/Logic/Indexer/Interfaces.cs)

Ответственность:

- lazy indexing подтвержденного артефакта;
- накопление нормализованных имен дочерних элементов;
- построение ограниченного дерева индексов;
- подготовка вспомогательных сигналов для будущего связывания и статистики.

Сейчас используется:

- `AppBuilder.ArtifactHandler()` вызывает `_indexer.BuildLazyIndex()` для каждого нового артефакта.

Практическая роль индекса:

- быстрое представление о содержимом install/data directory;
- накопление токенов по дочерним путям;
- база для будущих эвристик связывания и scoring.

### 5.10. Statistics

Файлы:

- [SystemStat.cs](../../src/Strata.Core/SystemWatcher/SystemStat.cs)

Статус:

- интерфейсно присутствует;
- пока не содержит вычислений.

Архитектурно модуль задуман как collector вторичных статистик при индексации.

## 6. Подробный pipeline сканирования

### 6.1. Bootstrap

1. `Program.cs` создает `Config`.
2. Пользовательские source paths добавляются через `SetCustomPath()`.
3. `SystemEnvairment` собирает дефолтные Windows paths.
4. Создается `SystemWatcher`.

### 6.2. Source aggregation

`SourceAggregation.GetSources()` строит список install-репозиториев:

- `Program Files`
- `Program Files (x86)`
- `Common Files`
- `Common Files (x86)`
- пользовательские `ProgramsDir`
- пользовательские `ManagersDir`
- пользовательские `GameDir`

`SourceAggregation.GetAppData()` возвращает data-корни:

- `%LocalAppData%`
- `%LocalAppData%\\Low`
- `%AppData%`
- `%ProgramData%`
- пользовательские `AppData`

### 6.3. Install scan

`FileSystemScanner.ScanSource()` запускает `ScanRepo()` по каждому root.

Внутри `ScanRepo()`:

1. выбирается scanner через `ScannerFactory`;
2. scanner отдает дочерние директории текущего узла;
3. для каждой директории собирается `DirectoryEvidence`:
   - `Path`
   - `Root`
   - `RelativePath`
   - `Name`
   - `Entries`
4. `DetectionEngine` вычисляет лучший `DetectionResult`;
5. если директория не детектирована, она откладывается в `notDetectedSubtree`;
6. recursion продолжается только по `notDetectedSubtree`;
7. недетектированные директории из ветвей, где ниже были успешные детекты, попадают в итоговый `notDetected`.

Это важная особенность: система не хранит все пропущенные пути подряд, а только те, которые лежат рядом с успешными находками и потому потенциально релевантны для bonding.

### 6.4. Application assembly

`AppBuilder.Build(detections, BuildMode.Full)` обрабатывает подтвержденные кандидаты.

Для каждого `DetectionResult`:

1. `TypeDetection` преобразуется в:
   - `BuildIntent`
   - `TypeArtifact`
   - `TypeEntity`
   - `ComponentEntity`
2. `AppSignatureParsersFactory` выбирает parser;
3. parser возвращает descriptor chain;
4. `BuildingMachine()` исполняет chain:
   - `NamespaceHandler`
   - `ProductHandler`
   - `ReleaseHandler`
   - `ArtifactHandler`
   - `ComponentHandler`
5. при создании артефакта вызывается `AppIndexer.BuildLazyIndex()`.

### 6.5. Bonding phase

`AppBuilder.Bonding(notDetected, out remains)` пытается привязать недетектированные директории.

Режимы:

- `AttachOnly` — для обычных путей: можно только присоединить к уже существующим сущностям;
- `CreateGhost` — для детерминированных репозиториев: допустимо создать ghost namespace/product/release, даже если детектор не подтвердил путь.

Результат:

- часть path-артефактов попадает в существующие `Namespace/Product`;
- непривязанные пути уходят в `remains`.

### 6.6. AppData scan

После install-scan система отдельно вызывает `FSScanner.ScanData(appData, out notDetected1)`.

От install-pass этот этап отличается:

- используется другой набор детекторов;
- цель смещается с install detection на data/config/logs/binaries detection;
- bonding этого слоя пока только намечен, но в `Refresh()` явно оставлен как следующий этап.

### 6.7. Driver scan placeholder

В конце `Refresh()` вызывается `SystemEnvairment.GetDrivers()`, но полноценный full-disk scan еще не реализован.

## 7. Источники сигналов

### 7.1. Реально используемые источники

- имя директории;
- относительный путь внутри репозитория;
- список дочерних файлов и директорий на верхнем уровне;
- имя корневого репозитория;
- архитектурные и version tokens, извлеченные из сегментов пути.

### 7.2. Специализированные репозитории

- `WindowsApps`
- `ModifiableWindowsApps`
- `Scoop`
- обычные install roots (`Program Files`, пользовательские `ProgramsDir`, `GameDir`)
- data roots (`AppData`, `ProgramData`)

### 7.3. Источники, предусмотренные архитектурой, но не включенные в scoring

- реестр Windows;
- ярлыки меню Пуск;
- package managers кроме частично поддержанного `Scoop`;
- services / scheduled tasks.

## 8. Scoring и heuristics

Текущий scoring полностью rule-based. Никакой ML или external ranking нет.

### 8.1. Базовая модель оценки

Каждый `EntityRules` состоит из:

- `Id`
- `TypeDetection`
- `Priority`
- `Threshold`
- корневого rule-tree (`AndRule`)

Каждый `IRuleNode` имеет:

- `Weight`
- `MinPhase`
- `Evaluate(context)`

### 8.2. Как считается score

#### Базовые правила

- `RequireRegex` — все паттерны должны совпасть, иначе `0`;
- `RequireAnyRegex` — достаточно любого совпадения;
- `OptionalRegex` — при отсутствии совпадений возвращает `0.001`, чтобы не обнулять весь матч;
- `HasExtensionRule` — проверяет наличие файлов по расширению;
- `RootPathRegex` — проверяет путь, а не entries;
- `RegexRule` — проверяет entries на один regex.

#### Композиции правил

- `AndRule`
  - суммирует взвешенные результаты;
  - делит на сумму весов;
  - в `Shallow` phase делает aggressive early stop, если подправило вернуло `0`.
- `OrRule`
  - берет лучшую ветку;
  - нормализует по весу выбранной ветки.
- `OptionalRule`
  - агрегирует необязательные сигналы;
  - при нуле возвращает `0.001`.
- `NotRule`
  - инвертирует матч.

### 8.3. Threshold и priority

Два измерения работают одновременно:

- `Priority` определяет, какой класс сущности важнее;
- `Threshold` определяет минимальный уровень уверенности для конкретного детектора.

Примеры:

- `WindowsStoreApp`: `Priority = 100`, `Threshold = 1`;
- `SteamGame` и `EpicGame`: `Priority = 90`;
- `GenericGame`: `Priority = 80`;
- `InstallDir`: `Priority = 75`;
- `SDK`: `Priority = 70`;
- `Installer`/`Updater`/`Uninstaller`: mid-priority;
- `Executables`: low-priority fallback.

### 8.4. Conflict resolution

`ConflictResolver.Resolve()` работает так:

1. сортирует кандидатов по `Priority`, затем по `Score`;
2. если результат один, возвращает его;
3. если у нескольких кандидатов одинаковый приоритет:
   - сравнивает top-2 по score;
   - если разница меньше `0.1`, возвращает `null`;
   - иначе выбирает лучший.

Следствие:

директория может намеренно остаться нераспознанной, если две гипотезы одинаково сильны. Это полезно для последующего bonding и снижает число ложных классификаций.

### 8.5. Ключевые эвристики

#### Install/application detection

- наличие `AppxSignature`, `AppxBlockMap`, `AppxManifest`, `AppxMetadata` для Windows Store app;
- путь внутри `steamapps\\common` для Steam game;
- наличие `egstore`, `engine`, `runtime`, `launcher` для Epic game;
- игровые сигналы: `launcher`, `steam_api*.dll`, `GameAssembly`, `MonoBleedingEdge`, `movies`, `audio`, `mods`, `maps`, `engine`, `textures`;
- install-dir сигналы: `license`, `config`, `setup`, `update`, `uninstall`, `.dll`, `.exe`, `.msi`, `bin`, `lib`, `include`.

#### Data/config/logs detection

- `config`, `settings`, `.yaml`, `.json`, `.ini`;
- `log`, `report`;
- `resources`, `data`, `license`, localization folders;
- исполняемые файлы внутри data-каталога.

#### Path semantics

- версия выделяется регулярными выражениями из сегмента;
- ветка распознается по словам `stable`, `preview`, `insider`, `beta`, `lts`, `release`, `dev`, `test`;
- архитектура распознается по `x64`, `x86`, `amd64`, `arm64`, `arm`.

## 9. Модель данных

### 9.1. Detection layer

#### `DirectoryEvidence`

Описание директории-кандидата:

- абсолютный путь;
- root-репозиторий;
- относительный путь;
- имя директории;
- верхнеуровневые entries.

#### `DetectionResult`

Результат классификации:

- `EntityId`
- `Type`
- `Priority`
- `Score`
- `Evidence`

### 9.2. Topology layer

#### `PathAtom`

Минимальная семантическая единица пути:

- `Kind`
- `Raw`
- `Normal`
- `Version`
- `Arch`
- `SegIdx`

#### `ArtifactDescriptor`

Упорядоченный элемент будущей доменной цепочки:

- `Role`
- `Name`
- `Path`
- `Version`
- `Channel`
- `Arch`

### 9.3. Domain model

#### `Namespace`

Представляет домен продукта или вендора:

- `ID`
- `Products`
- `Artifacts`
- `Alliases`
- `Fingerprint`
- `IsGhost`

#### `Product`

Представляет продукт внутри namespace:

- `Namespace`
- `Name`
- `Key`
- `Type`
- `Alliases`
- `Fingerprint`
- `RegistryRoots`
- `Source`
- `Size`
- `Artifacts`
- `Components`
- `Releases`
- `IsGhost`

#### `Release`

Представляет конкретную версию:

- `Key`
- `Product`
- `Version`
- `Channel`
- `Size`
- `Artifacts`

#### `ArtifactBase`

Базовый физический артефакт:

- `Path`
- `Type`
- `Size`
- `Arch`
- `Index`

Наследники:

- `ReleaseArtifact`
- `ProductArtifact`
- `NSArtifact`

#### `ComponentBase`

Компонент продукта или релиза:

- `Name`
- `Path`
- `Type`
- `Size`

Наследники:

- `ReleaseComponent`
- `ProductComponent`

### 9.4. In-memory repository

`AppLibrary` — это текущий in-memory graph store.

Он хранит:

- словарь namespace по ключу;
- словарь products;
- словарь releases;
- словарь artifacts.

На текущем этапе это основной runtime state всего pipeline.

### 9.5. Index model

#### `Index`

Индекс директории:

- `Path`
- `Name`
- `ChildNames`
- `Parent`
- `Childs`

#### `FileEntry`

Плоская file-level запись:

- `Path`
- `Size`
- `LastWriteTimeUtc`
- `Attributes`
- `Extension`

## 10. Зависимости между модулями

```text
Program
  -> Config / SystemEnvairment
  -> SystemWatcher

SystemWatcher
  -> SourceAggregation
  -> FileSystemScanner
  -> AppBuilder
  -> AppIndexer
  -> AppLibrary

FileSystemScanner
  -> ScannerFactory
  -> DetectionEngine
  -> Helpers

DetectionEngine
  -> EntityRules
  -> RuleNodes
  -> DirectoryEvidence

AppBuilder
  -> AppSignatureParsersFactory
  -> PathTopology / specialized parsers
  -> TypeConversions / DetectionIntent
  -> AppLibrary
  -> AppIndexer

AppIndexer
  -> Tokenizer
  -> Helpers
  -> SystemStat
```

## 11. Ограничения и риски текущей архитектуры

- детекция целиком завязана на filesystem shape, без реестровых и shell-сигналов;
- отсутствует persistence, поэтому результат живет только в памяти процесса;
- нет стабильного identity resolution между различными источниками, кроме path-topology и ключей сборки;
- `Bonding` пока лучше работает на детерминированных структурах, чем на произвольных appdata-хвостах;
- `SystemStat` и `RegistryScaner` пока не дают архитектурной пользы;
- часть naming в коде историческая: `SystemWatcher`, `Scaners`, `Envairment`.

## 12. Рекомендуемое направление развития

### Ближайшие шаги

- реализовать `RegistryScaner` как отдельный source layer, а не смешивать его со scanner logic;
- довести bonding для `AppData` до рабочего состояния;
- вынести `Program.cs` из исследовательского режима и отделить тесты regex/tokenizer;
- добавить persistence layer для `AppLibrary` и индексов.

### Среднесрочные шаги

- ввести unified `ScanSession`;
- хранить provenance каждого артефакта и сигнала;
- добавить отдельный scoring stage для cross-source confirmation;
- перевести `SystemWatcher` в реальный incremental coordinator с FS events и diff scan.

## 13. Итог

Текущая архитектура `ConsoleApp1` уже не соответствует старому описанию как многоисточниковый Windows inventory engine. По факту это rule-based filesystem detection pipeline с сильной семантикой пути и аккуратной доменной сборкой. Именно это и стоит считать актуальным архитектурным ядром проекта на текущем этапе.
