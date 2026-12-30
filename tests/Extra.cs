using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using Barotrauma;
using Barotrauma.LuaCs.Data;
using Barotrauma.Networking;
using HarmonyLib;
using SkillsUnbound;
using SettingsMenu = SkillsUnbound.SettingsMenu;
using Settings = SkillsUnbound.Settings;
using Plugin = SkillsUnbound.Plugin;

public static partial class Tests
{
    static void ExtraTests(string root,Harmony fixture)
    {
        Menu(root);
        StartupSettings();
        Wire(root);
        Gameplay(fixture);
    }

    static void Menu(string root)
    {
        var xml=XDocument.Load(Path.Combine(root,"Config/SettingsShared.xml"));
        var entries=new Dictionary<string,ISettingBase>();
        foreach(var el in xml.Root.Element("Settings").Elements("Setting"))
        {
            var info=new ConfigInfo {InternalName=(string)el.Attribute("Name"),DataType=(string)el.Attribute("Type"),Element=el};
            entries[info.InternalName]=info.DataType switch
            {
                "bool"=>new SettingEntry<bool>.Factory().CreateInstance(info,null),
                "int"=>new SettingEntry<int>.Factory().CreateInstance(info,null),
                "string"=>new SettingEntry<string>.Factory().CreateInstance(info,null),
                _=>throw new Exception("Unexpected entry")
            };
        }
        ISettingBase<T> Editor<T>(string key) where T:IEquatable<T>,IConvertible => (ISettingBase<T>)entries[key];
        var initial=new Settings();
        var path=Path.Combine(Environment.CurrentDirectory,"MenuTest.json");
        Diagnostics.DirectoryPath=Path.Combine(Environment.CurrentDirectory,"MenuLogs");
        using(new SettingsMenu(k=>entries[k],initial,path,Console.WriteLine))
        {
            foreach(var value in new[]{"0.01","0,25","1.5","10.0"})
            {
                Editor<string>("GlobalMultiplier").TrySetValue(value);
                Near(Settings.Load(path).GlobalMultiplier,float.Parse(value.Replace(',','.'),System.Globalization.CultureInfo.InvariantCulture),"LuaCs menu persists "+value,0);
            }
            Editor<bool>("EnableSkillUncap").TrySetValue(false);
            Check(Editor<int>("OutpostStockLimit").Value==100,"default outpost stock limit");
            Editor<int>("OutpostStockLimit").TrySetValue(75);
            Editor<int>("OutpostStockLimit").TrySetValue(0);
            Check(Editor<int>("OutpostStockLimit").Value==75,"reject invalid outpost limit");
            Editor<int>("MaximumSkillLevel").TrySetValue(250);
            Editor<string>("FarmingMultiplier").TrySetValue("0.01");
            foreach(string invalid in new[]{"NaN","-1","Infinity","1.2.3"})
            {
                Editor<string>("FarmingMultiplier").TrySetValue(invalid);
                Check(Editor<string>("FarmingMultiplier").Value=="0.01" && Settings.Load(path).FarmingMultiplier==0.01f,"rollback "+invalid);
            }
            Check(initial.GlobalMultiplier==1 && initial.EnableSkillUncap,"live rules remain stable");
            Editor<bool>("DiagnosticLogging").TrySetValue(true);
            Check(Diagnostics.Enabled,"local logging enabled immediately");
            for(int i=0;i<1700;i++) Diagnostics.Write(new string('x',510));
            var logs=new DirectoryInfo(Diagnostics.DirectoryPath).GetFiles();
            Check(logs.Length==2 && logs.All(f=>f.Length<=Diagnostics.Limit),"2 bounded log files");
            Editor<bool>("DiagnosticLogging").TrySetValue(false);
            Check(!Diagnostics.Enabled,"logging disabled immediately");
        }
        var reload=Settings.Load(path);
        Editor<string>("FarmingMultiplier").TrySetValue("20");
        using(new SettingsMenu(k=>entries[k],reload,path,Console.WriteLine))
            Check(Editor<string>("FarmingMultiplier").Value=="0.01" && !reload.EnableSkillUncap &&
                reload.OutpostStockLimit==75 && reload.MaximumSkillLevel==250 && reload.GlobalMultiplier==10,"menu reopen and listener cleanup");
    }

    static void StartupSettings()
    {
        Check(Plugin.IsHosted(new[]{"-name","Test","-ownerkey","1"}) &&
              !Plugin.IsHosted(new[]{"-port","27015"}) && !Plugin.IsHosted(null),
              "hosting process distinguished from dedicated server");
        string root=Path.Combine(Environment.CurrentDirectory,"settings-"+Guid.NewGuid().ToString("N"));
        string json=Path.Combine(root,"SkillsUnbound","Config.json");
        string menuElement="Skills_x0020_Unbound";
        string xml=Path.Combine(root,menuElement,"SettingsData.xml");
        Directory.CreateDirectory(Path.GetDirectoryName(xml));
        var log=new List<string>();
        Settings Read(bool menu=true)=>Settings.LoadSession(json,false,menu,log.Add);
        void Write(string contents)
        {
            File.WriteAllText(xml,"<Configuration><"+menuElement+">"+contents+"</"+menuElement+"></Configuration>");
            File.SetLastWriteTimeUtc(xml,DateTime.UtcNow.AddMinutes(1));
        }
        try
        {
            Write("<MechanicalMultiplier Value='1.5'/><Above100Multiplier Value='0,25'/><DiminishingReturns Value='False'/>");
            var loaded=Read();
            Check(loaded.MechanicalMultiplier==1.5f && loaded.Above100Multiplier==0.25f &&
                  !loaded.DiminishingReturns && !File.Exists(json),"pre-plugin edits work without JSON");
            new Settings{MechanicalMultiplier=99,HelmMultiplier=3,MaximumSkillLevel=450}.Save(json);
            Write("<MechanicalMultiplier Value='1'/><GlobalMultiplier Value='0.01'/><DiminishingReturns Value='False'/>");
            string original=File.ReadAllText(xml);
            loaded=Read();
            Check(loaded.MechanicalMultiplier==1 && loaded.GlobalMultiplier==0.01f && loaded.HelmMultiplier==3 &&
                  loaded.MaximumSkillLevel==450 && !loaded.DiminishingReturns,"new menu overrides only explicit fields in older JSON");
            Check(Read(false).MechanicalMultiplier==99 && Settings.Load(json).MechanicalMultiplier==99 &&
                  File.ReadAllText(xml)==original,"dedicated JSON unchanged and session reads do not write settings");
            Check(Settings.LoadSession(json,true,true,log.Add).MechanicalMultiplier==99,"separate dev menu");
            File.SetLastWriteTimeUtc(xml,DateTime.UtcNow.AddMinutes(-2));
            Check(Read().MechanicalMultiplier==99,"newer manual JSON wins");
            Write("<MechanicalMultiplier Value='NaN'/><MaximumSkillLevel Value='-1'/><HelmMultiplier Value='10.0'/><EnableSkillUncap Value='false'/>");
            loaded=Read();
            Check(loaded.MechanicalMultiplier==99 && loaded.MaximumSkillLevel==450 &&
                  loaded.HelmMultiplier==10 && !loaded.EnableSkillUncap,"invalid menu fields isolated and valid edits preserved");
            Write("<MaximumSkillLevel Value='135'/><MechanicalMultiplier Value='0'/>");
            Check(Read().MaximumSkillLevel==135 && Read().MechanicalMultiplier==0,"saved menu cap and zero XP");
            Write("<Invalid");
            Check(Read().MechanicalMultiplier==99 && log.Last().Contains("Could not read"),"malformed menu falls back to JSON");
        }
        finally { Directory.Delete(root,true); }
    }

    static void Wire(string root)
    {
        var folder=Path.Combine(root,".work");
        const float actual=123456.75f;
        var id="customskill".ToIdentifier();
#if SERVER
        var s=Plugin.Local=new Settings{DiminishingReturns=false, GlobalMultiplier=1.5f, Above100Multiplier=0.25f};
        var c=Make(100);
        int before=events;
        Earn(c,0.1f);
        Check(events==before,"native sub-0.1 event suppression");
        Earn(c,0.2f);
        Check(events==before+1,"native skill notification over 0.1");
        c=Make(actual,id.Value);
        void Save(string name,ReadWriteMessage message)
        {
            File.WriteAllBytes(Path.Combine(folder,name),message.Buffer.Take(message.LengthBytes).ToArray());
        }
        var update=new ReadWriteMessage();
        c.ServerEventWrite(update,null,new Character.UpdateSkillsEventData(id,true));
        Save("native.bin",update);
        var rules=new ReadWriteMessage();
        ServerRules.Write(rules);
        Save("rules.bin",rules);
        Check(s.GlobalMultiplier==1.5f,"server wrote native event and independent rules snapshot");
#else
        ReadWriteMessage Read(string name)
        {
            byte[] bytes=File.ReadAllBytes(Path.Combine(folder,name));
            return new ReadWriteMessage(bytes,0,bytes.Length*8,true);
        }
        Plugin.Local=new Settings{GlobalMultiplier=999};
        GameMain.Client=Bare<GameClient>();
        try
        {
            var c=Make(250,id.Value);
            Earn(c,40,id.Value);
            Near(Level(c,id.Value),250,"client cannot award XP");
            Check(!Plugin.Authority && Plugin.Status().Contains("Awaiting"),"client does not report local rates as active");
            c.ClientEventRead(Read("native.bin"),0);
            Near(Level(c,id.Value),actual,"DedicatedServer.ServerEventWrite -> Barotrauma.ClientEventRead",0);
            ServerRules.Receive(Read("rules.bin"));
            Check(ServerRules.Current.GlobalMultiplier==1.5f && ServerRules.Current.Above100Multiplier==0.25f
                && Plugin.Local.GlobalMultiplier==999 && Plugin.Status().Contains("Global=1.5"),"server rules displayed independently");
            var foreign=new ReadWriteMessage();
            foreign.WriteString("unrecognized");
            foreign.BitPosition=0;
            ServerRules.Receive(foreign);
            Check(ServerRules.Current==null,"mismatched snapshot rejected");
            ServerRules.Receive(Read("rules.bin"));
        }
        finally {GameMain.Client=null; ServerRules.Tick();}
        Check(ServerRules.Current==null && Plugin.Authority,"disconnect clears server settings");
#endif
    }
}
