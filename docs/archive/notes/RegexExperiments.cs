using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace Strata_Unit;

internal static class RXTests
{
    internal static void Run()
    {
        TestRegex();
        DebugRX();
        TestRXVersions();
    }

    internal static void TestRegex()
    {
        var rule1 = @"(?<!un)instal";
        var test11 = Regex.Match(@"uninstall000.exe", rule1, RegexOptions.IgnoreCase);
        var test12 = Regex.Match(@"install000.exe", rule1, RegexOptions.IgnoreCase);

        var rule2 = @"^(?!.*desktop\.ini).*\.ini";
        var test21 = Regex.Match(@"desktop.ini", rule2, RegexOptions.IgnoreCase);
        var test22 = Regex.Match(@"desk2top.ini", rule2, RegexOptions.IgnoreCase);
    }

    internal static void TestRXVersions()
    {
        var positive = PositiveTestVersions();
        var negative = NegativeTestVersions();

        //TestRXAssert(positive, TestRx1(), true);
        //TestRXAssert(positive, TestRx2(), true);
        //TestRXAssert(positive, TestRx3(), true); // broke
        //TestRXAssert(positive, TestRx4(), true);
        //TestRXAssert(positive, TestRx5(), true);
        //TestRXAssert(positive, TestRx6(), true);
        //TestRXAssert(positive, TestRx7(), true);
        TestRXAssert(positive, TestRx8(), true);

        //TestRXAssert(negative, TestRx1(), false); // broke
        //TestRXAssert(negative, TestRx2(), false); // broke
        //TestRXAssert(negative, TestRx3(), false);
        //TestRXAssert(negative, TestRx4(), false);
        //TestRXAssert(negative, TestRx5(), false);
        //TestRXAssert(negative, TestRx6(), false);
        //TestRXAssert(negative, TestRx7(), false);
        TestRXAssert(negative, TestRx8(), false);

        var cnt = 100000;
        TestPerformRX(positive, TestRx1(), cnt, "1");
        //TestPerformRX(positive, TestRx2(), cnt, "2");
        //TestPerformRX(positive, TestRx3(), cnt, "3");
        TestPerformRX(positive, TestRx4(), cnt, "4");
        TestPerformRX(positive, TestRx5(), cnt, "5");
        TestPerformRX(positive, TestRx6(), cnt, "6");
        TestPerformRX(positive, TestRx7(), cnt, "7");
        TestPerformRX(positive, TestRx8(), cnt, "8");
    }

    static string[] PositiveTestVersions()
    {
        return [
            "jdk-21.0.8", "jre1.8.0_471", "TEdit-4.8.5",
        "147.0.7703.0", "170", "v3.5", "13.1",
        "Microsoft Visual Studio 10.0",
        "NetBeans-25", "jdk-23",
        ".Wintoys_2.4.12.0_x64__",
        "Edition.v 1.9.32.0.8 + 3 DLC",
        "Microsoft Web Deploy V3", "Duncrush.v1.0.1"
        ];
    }
    static string[] NegativeTestVersions()
    {
        return [
            "Spider-Man 2 The Game",
        "Farm Frenzy 4",
        "Веселая ферма 2. Печем пиццу",
        "Command and Conquer 3 - Kanes Wrath",
        "NASCAR Heat 5", "java8-windows-64",
        "teamspeak3-server_win64",
        "339A6383-7862-46DA-8A9D-E84180EF9424",
        "6EE02C78-E908-493B-B1A6-D64AFC53002F"
        ];
    }

    static void TestPerformRX(string[] test, Regex RX, int count, string id)
    {
        var start = DateTime.Now;
        for (int i = 0; i < count; i++)
        {
            TestRX(test, RX);
        }
        var end = DateTime.Now;
        Console.WriteLine($"{id} : {end - start}");
    }

    static void TestRX(string[] test, Regex RX)
    {
        foreach (var item in test)
        {
            var m = RX.Match(item);
        }
    }

    static void TestRXAssert(string[] test, Regex RX, bool aspected)
    {
        foreach (var item in test)
        {
            var m = RX.Match(item);
            Debug.Assert(m.Success == aspected, $"{item} - false");
        }
    }

    static Regex TestRx1()
    {
        var rule = @"(?<![a-z])(?:\b|[-_ ]|(?<=\\)|(?<=/))v?(?:\d+\.)*\d+(?:[._-]\d+)*(?!\s*[a-z])";
        return new Regex(rule, RegexOptions.IgnoreCase | RegexOptions.Compiled);
    }
    static Regex TestRx2()
    {
        var rule = @"(?:^|(?<=[-_.\s]))(?:v|ver|version|build)?[-_.\s]*\d+(?:[._-]\d+)*(?![a-z])";
        return new Regex(rule, RegexOptions.IgnoreCase | RegexOptions.Compiled);
    }
    static Regex TestRx3()
    {
        var rule = @"^\d+$|\d+\.\d+(?:\.\d+)*|(?:[-_.\s])(?:v|ver|version|build)[-_.\s]*\d+";
        return new Regex(rule, RegexOptions.IgnoreCase | RegexOptions.Compiled); //-broken
    }
    static Regex TestRx4()
    {
        var rule = @"(^\d+$)|(?:\d+(?:[._-]\d+)+)|((?:(?:[-_])|[-_\.\s](?:v|ver|version|build)[-_\.\s]*)(\d+))"; //- my
        return new Regex(rule, RegexOptions.IgnoreCase | RegexOptions.Compiled);
    }
    static Regex TestRx5()
    {
        var rule = @"(^\d+$)|(?:\d+(?:[._-]\d+)+)|(?:[-_]|(?:^|[-_\.\s])(?:v|ver|version|build)[-_\.\s]*)(\d+)"; //- finally?
        return new Regex(rule, RegexOptions.IgnoreCase | RegexOptions.Compiled);
    }
    static Regex TestRx6()
    {
        var rule = @"^\d+$|\d+(?>[._-]\d+)+\b|(?:[-_]|(?:^|[-_.\s])(?:v|ver|version|build)[-_.\s]*)\d+\b"; //- optimized?
        return new Regex(rule, RegexOptions.IgnoreCase | RegexOptions.Compiled);
    }

    static Regex TestRx7()
    {
        var rule = @"^\d+$|\d+(?:[._-]\d+)+|(?:[-_]|(^|[-_\.\s])(v|ver|version|build)[-_\.\s]*)\d+"; //- TOP?
        return new Regex(rule, RegexOptions.IgnoreCase | RegexOptions.Compiled);
    }

    static Regex TestRx8()
    {
        var rule = @"(?:^|[-._]|(?:^|[-._\s])(?:v|ver|version|build)[-._\s]*)(\d+(?:[-._]\d+)*\b)"; //- Test
        return new Regex(rule, RegexOptions.IgnoreCase | RegexOptions.Compiled);
    }

    static void DebugRX()
    {
        //var rule = @"(?:^|[-_]|(?:\b|[-_.](?:v|ver|version|build)[-_.\s]*))(\d+(?:[._]\d+)*)"; //- Test
        var rule = @"(?:^|[-._]|(?:^|[-._\s])(?:v|ver|version|build)[-._\s]*)(\d+(?:[-._]\d+)*\b)"; //- Test
        var rx = new Regex(rule, RegexOptions.IgnoreCase | RegexOptions.Compiled);

        string[] vals = ["17", "jdk-21.0.8", "asd-v_1", "asd v-1", "asd v3.11", "asd v3", "-v-1", "v.1.11"];
        foreach (var item in vals)
        {
            var m = rx.Match(item);
            if (!m.Success)
            {
                Debugger.Break();
            }
        }
        Debugger.Break();
    }

}
