using System;
using System.Collections.Generic;
using System.Linq;
class WorkflowTests
{
    static void Test(string title, int count, int code, bool removed, bool expected)
    {
        var events = new List<string>();
        var apps = new List<Target>();
        for (int i=0;i<count;i++) apps.Add(new Target("安装项","SOLIDWORKS 2026 SP0","",i.ToString()){
            Exe="stub", Args="/remove stub"
        });
        try
        {
            Cleanup.AfterOfficial(() => apps.ToList(), app => {
                events.Add("official");
                if (removed) apps.Remove(app);
                return code;
            }, msg => {}, () => {
                events.Add("scan"); return apps;
            }, () => false, ms => {}, false);
            if (!expected) throw new InvalidOperationException("unexpected success");
        }
        catch(Exception e)
        {
            if (expected || e is InvalidOperationException) throw;
        }
        string order = String.Join(",", events);
        string correct = String.Join(",", Enumerable.Repeat("official", expected ? count : 1)
            .Concat(expected ? new[] {"scan"} : new string[0]));
        if (order != correct) throw new Exception(title + " " + order);
        Console.WriteLine(title + " passed  " + order);
    }
    static void Handoff(string title, bool attach, bool remove, int exitCode)
    {
        int clock = 0, launches = 0, scans = 0;
        bool started = attach, earlyRead = false, stopped = false;
        var manager = new Target("安装项", "SOLIDWORKS 2026 SP0", "", "manager") {
            Exe = "stub", Args = "/remove stub"
        };
        // Launcher exits before the actual GUI starts. The GUI also restarts once.
        Func<bool> active = () => started && ((clock >= (attach ? 0 : 2000) && clock < 8000) ||
            (clock >= 9600 && clock < 72000));
        Func<List<Target>> installed = () => {
            if (started && clock < 72000) earlyRead = true;
            if (clock >= 78000 && remove) return new List<Target>();
            return new List<Target> { manager };
        };
        try
        {
            Cleanup.AfterOfficial(installed, item => {
                launches++; started = true; return exitCode;
            }, msg => {}, () => {
                scans++; return new List<Target>();
            }, active, ms => {
                clock += ms;
                if (clock > 95000) throw new Exception("timeout");
            }, attach);
        }
        catch (OfficialPaused) { stopped = true; }
        bool success = remove && exitCode == 0;
        if (earlyRead || clock < 75200 || launches != (attach ? 0 : 1) ||
            scans != (success ? 1 : 0) || stopped == success)
            throw new Exception("handoff check failed: " + title);
        Console.WriteLine(title + " passed  simulated time " + clock + "ms, scans " + scans);
    }
    public static void Main()
    {
        Test("success",1,0,true,true);
        Test("cancel",1,1602,false,false);
        Test("failure",1,1603,false,false);
        Test("reboot",1,3010,true,false);
        Test("still installed",1,0,false,false);
        Test("already removed",0,0,false,true);
        Test("multiple versions",2,0,true,true);
        Handoff("delayed child + restart + registry lag",false,true,0);
        Handoff("already running",true,true,0);
        Handoff("closed without uninstall",false,false,0);
        Handoff("cancelled",false,false,1602);
        Handoff("reboot",false,true,3010);
        if (!Cleanup.IsMain(new Target("安装项","SOLIDWORKS 2026 SP0","","MSI"))) throw new Exception();
        if (Cleanup.IsMain(new Target("安装项","SOLIDWORKS CAM 2026 SP0","","MSI"))) throw new Exception();
    }
}
