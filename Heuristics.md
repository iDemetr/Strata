
Install Pattern 0:
repo -> AppName
- uninstall app\uninstal*.exe\bat\ps1
- updater.exe\bat\ps1
- "app name".exe\bat\ps1
Install Pattern 1:
repo -> AppName
- "app name".exe\bat\ps1
- ? uninstall app\uninstal*.exe\bat\ps1
- ? resources
- ? locales
Install Pattern 2:
repo -> domen -> AppName
- "app version"
	- uninstall app\uninstal*.exe\bat\ps1
	- "app name"..exe\bat\ps1
- ? "launch".exe\bat\ps1
Install Pattern 3:
repo -> domen -> AppName
- ? Bin
	- ? locales \ localization
	- ? "app name".exe\bat\ps1
	- ? "setup\instal*".exe\bat\ps1
- ? Lib
- ? Include