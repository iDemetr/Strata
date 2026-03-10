
using System.Text.RegularExpressions;

using ConsoleApp1;
using ConsoleApp1.SystemWatcher;

Console.WriteLine("Hello, World!");
//TestRegex();

var conf = new Config();
var watcher = new SystemWatcher(conf);

conf.SetCustomPath(ESourceType.ProgramsDir, "C:\\Programs");
conf.SetCustomPath(ESourceType.ProgramsDir, "D:\\Programs");
conf.SetCustomPath(ESourceType.GameDir, "C:\\Game");
conf.SetCustomPath(ESourceType.GameDir, "D:\\Game");

watcher.Refresh();

Console.WriteLine("=======================================================================");
Console.WriteLine(watcher.Library.ToString());

void TestRegex()
{
    var rule1 = @"(?<!un)instal";
    var test11 = Regex.Match(@"uninstall000.exe", rule1, RegexOptions.IgnoreCase);
    var test12 = Regex.Match(@"install000.exe", rule1, RegexOptions.IgnoreCase);

    var rule2 = @"^(?!.*desktop\.ini).*\.ini";
    var test21 = Regex.Match(@"desktop.ini", rule2, RegexOptions.IgnoreCase);
    var test22 = Regex.Match(@"desk2top.ini", rule2, RegexOptions.IgnoreCase);
}