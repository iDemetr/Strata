
using CORE;
using CORE.ConfigsAndPolicy;
using CORE.SystemWatcher;

using Strata_Unit;

Console.WriteLine("Hello, World!");

var conf = new Config();
conf.SetCustomPath(ESourceType.ProgramsDir, "C:\\Programs");
conf.SetCustomPath(ESourceType.ProgramsDir, "D:\\Programs");
conf.SetCustomPath(ESourceType.ProgramsDir, "D:\\Programs\\portables");
conf.SetCustomPath(ESourceType.GameDir, "C:\\Game");
conf.SetCustomPath(ESourceType.GameDir, "D:\\Game");

var env = new SystemEnvairment(conf);
var watcher = new SystemWatcher(conf, env);

watcher.Refresh();

Console.WriteLine("=======================================================================");
//Console.WriteLine(watcher.Library.ToString());

var path = Path.GetFullPath("..\\..\\..\\..\\AppLibrary.txt");
File.WriteAllText(path, watcher.Library.ToString());