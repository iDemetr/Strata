
using System.Text.RegularExpressions;

using ConsoleApp1;
using ConsoleApp1.SystemWatcher;

Console.WriteLine("Hello, World!");

//var rule1 = @"(?<!un)instal";
//var test11 = Regex.Match(@"uninstall000.exe", rule1, RegexOptions.IgnoreCase);
//var test12 = Regex.Match(@"install000.exe", rule1, RegexOptions.IgnoreCase);

//var rule2 = @"^(?!.*desktop\.ini).*\.ini";
//var test21 = Regex.Match(@"desktop.ini", rule2, RegexOptions.IgnoreCase);
//var test22 = Regex.Match(@"desk2top.ini", rule2, RegexOptions.IgnoreCase);

var conf = new Config();
var watcher = new SystemWatcher(conf);

conf.SetCustomPath(ESourceType.ProgramsDir, "C:\\Programs");
conf.SetCustomPath(ESourceType.ProgramsDir, "D:\\Programs");
conf.SetCustomPath(ESourceType.GameDir, "C:\\Game");
conf.SetCustomPath(ESourceType.GameDir, "D:\\Game");

watcher.Refresh();

Console.WriteLine("=======================================================================");
Console.WriteLine(watcher.Library.ToString());



//var path = "C:\\Program Files\\AMD";
////foreach (string path in args)
//{
//    if (File.Exists(path))
//    {
//        // This path is a file
//        ProcessFile(path);
//    }
//    else if (Directory.Exists(path))
//    {
//        // This path is a directory
//        ProcessDirectory(path);
//    }
//    else
//    {
//        Console.WriteLine("{0} is not a valid file or directory.", path);
//    }
//}


//// Process all files in the directory passed in, recurse on any directories
//// that are found, and process the files they contain.
//void ProcessDirectory(string targetDirectory)
//{
//    // Process the list of files found in the directory.
//    var fileEntries = Helpers.GetEntriesByAdvansedPattern(targetDirectory, "*\\?eports\\*.xml");
//    foreach (string fileName in fileEntries)
//        ProcessFile(fileName);

//    // Recurse into subdirectories of this directory.
//    var subdirectoryEntries = Directory.GetDirectories(targetDirectory);
//    foreach (string subdirectory in subdirectoryEntries)
//        ProcessDirectory(subdirectory);
//}

//// Insert logic for processing found files here.
//void ProcessFile(string path)
//{
//    Console.WriteLine("Processed file '{0}'.", path);
//}
