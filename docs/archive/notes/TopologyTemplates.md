
## Паттерн A: Vendor\Product\
**Примеры:**
- `JetBrains\Rider`
- `Adobe\Photoshop`
- `ASUS\ROG Live Service`
- `Huawei\HwSmartAudio`
- `NVIDIA Corporation\NvTelemetry`

---

## Паттерн B: Vendor\Product\Release\
**Примеры:**
- `Google\GoogleUpdater\143.0.7482.0`
- `Microsoft\EdgeCore\145.0.3800.82.old`
- `Xilinx\Vivado\2019.1`

---

## Паттерн C: Product\Release\Component\
**Примеры:**
- `Microsoft SQL Server\170\License Terms`
- `Microsoft SQL Server\170\Shared`
- `Microsoft SQL Server\80\COM`
- `Microsoft SQL Server\80\Tools`
- `Microsoft SQL Server\90\Shared`

---

## Паттерн D: Vendor\Release\Product\
**Примеры:**
- `altera\13.1\quartus`
- `Microsoft Visual Studio\Shared\Common`
- `Microsoft Visual Studio 10.0\Common7\IDE`

---

## Паттерн E: Vendor|Product\Container\Component|Product\
**Примеры:**
- `Microsoft Visual Studio\Shared\Common`
- `Microsoft Visual Studio 10.0\Common7\IDE`
- `AMD\CNext\CNext`

---

## Паттерн F: Vendor\Product\Component\
**Примеры:**
- `NVIDIA Corporation\Installer2\Display.Driver.{76243124-CF74-4413-9094-486B4139D21C}`
- `NVIDIA Corporation\Installer2\NvContainer.{E2B6070B-4C4B-427C-9399-84FDA5D38E59}`
- `NVIDIA Corporation\Installer2\installer.{CB40359C-7C1E-469D-A8F4-6C741D85E436}`
- `Android\android-sdk\build-tools`
- `Xilinx\.xinstall\Vivado_2019.1`
- `Epic Games\Launcher\Engine`

---

## Паттерн G: WindowsApps специфичная структура
`WindowsApps\[Publisher].[Product]_[Version]_[Architecture]_[Token]`
**Примеры:**
- `WindowsApps\371WilliamHa.Dropshelf_1.0.10.0_neutral_~_k4fd9x19b0jec`
- `WindowsApps\Microsoft.DesktopAppInstaller_2026.131.32.0_neutral_~_8wekyb3d8bbwe`
- `WindowsApps\CanonicalGroupLimited.Ubuntu_2404.1.68.0_neutral_~_79rhkp1fndgsc`

**Внутри могут быть split-папки:**
- `..._neutral_split.language-ru_...`
- `..._neutral_split.scale-100_...`

---

## Паттерн K: Игровая специфика Container|Vendor\Product\Component
**Примеры:**
- `Minecraft\CenturyMine`
- `Minecraft\CenturyMine\TechnoMagic`
- `Minecraft\Dreamfinity`
- `Steam RIP\Gang Beasts`
- `Веселая ферма\Веселая ферма 3. Викинги`

---

## Паттерн L: Простой продукт в корне без вендора Product\
**Примеры:**
- `Bonjour`
- `Git`
- `nodejs`
- `Notepad++`
- `Obsidian`
- `qBittorrent`
- `WinRAR`

---

## Паттерн M: Вендор без продукта или системная папка Vendor\ — дальше не раскладывается на Product
**Примеры:**
- `Microsoft`
- `Microsoft Office`
- `Common Files`
- `Windows NT`
- `MSBuild`
- `Reference Assemblies`

---

## Паттерн N: Временные/кэш/служебные артефакты Vendor\Product\Any
**Примеры:**
- `Google\GoogleUpdater\crx_cache`
- `Microsoft\Temp`
- `Microsoft\EdgeCore\Optimized`

---