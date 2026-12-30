using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Xml.Linq;
using Barotrauma;
using Barotrauma.Items.Components;
using Barotrauma.Networking;
using HarmonyLib;
using Microsoft.Xna.Framework;
using SkillsUnbound;
using Plugin = SkillsUnbound.Plugin;
using Settings = SkillsUnbound.Settings;
[assembly: IgnoresAccessChecksTo("SkillsUnbound")]
[assembly: IgnoresAccessChecksTo("Barotrauma")]
[assembly: IgnoresAccessChecksTo("DedicatedServer")]
[assembly: IgnoresAccessChecksTo("BarotraumaCore")]

public static partial class Tests
{
    static T Bare<T>() => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
    static FieldInfo Field(object obj, string key) => AccessTools.Field(obj.GetType(),key) ?? throw new MissingFieldException(obj.GetType().Name,key);
    static void Set(object obj, string key, object value) => Field(obj,key).SetValue(obj,value);
    static void Init(object obj, params string[] keys)
    {
        foreach(string key in keys) Set(obj,key,Activator.CreateInstance(Field(obj,key).FieldType));
    }
    static int passed;
    static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception("FAILED " + message);
        passed++;
        Console.WriteLine("PASS " + message);
    }
    static void Near(float actual, float expected, string label, float tolerance=0.00001f) =>
        Check(Math.Abs(actual-expected)<=tolerance, $"{label} -> {actual:R} (expected {expected:R})");

    static Character Make(float level, string id="mechanical", bool talent=false, string job="mechanic")
    {
        // Minimal character fixture based on the QU release's skill regression tests.
        var c=Bare<Character>();
        var info=Bare<CharacterInfo>();
        var hp=Bare<CharacterHealth>();
        Init(c,"statValues","wearableStatValues","wearableSkillModifiers","characterTalents","abilityResistances","Properties");
        Init(info,"SavedStatValues","<UnlockedTalents>k__BackingField");
        Init(hp,"afflictions");
        Set(c,"info",info);
        Set(c,"<CharacterHealth>k__BackingField",hp);
        Set(hp,"Character",c);
        Set(hp,"<MaxVitality>k__BackingField",100f);
        Set(hp,"vitality",100f);
        Set(info,"character",c);
        if(talent) Set(c,"abilityFlags",AbilityFlags.GainSkillPastMaximum);
#if SERVER
        Init(info,"prevSentSkill");
#else
        Init(c,"guiMessages");
#endif
        var xml=new XElement("job",new XAttribute("identifier",job),new XElement("skill",new XAttribute("identifier",id),new XAttribute("level",level)));
        info.Job=new Job(new ContentXElement(null,xml));
        return c;
    }
    static float Level(Character c,string id="mechanical") => c.Info.Job.GetSkillLevel(id.ToIdentifier());
    static void Earn(Character c,float gain=40,string id="mechanical") => c.Info.ApplySkillGain(id.ToIdentifier(),gain);
    static void Reload(Character c, string id="mechanical")
    {
        float original=Level(c,id);
        var xml=c.Info.Job.Save(new XElement("character"));
        c.Info.Job=new Job(new ContentXElement(null,XElement.Parse(xml.ToString())));
        Near(Level(c,id),original,"Job.Save/XML/Job load " + id,0);
    }
    static bool Skip() => false;
    static bool Yes(ref bool __result) { __result=true; return false; }
    static int events;
    static bool Capture() { events++; return false; }

    static void Exercise()
    {
        Plugin.Local=new Settings();
        var c=Make(99);
        for(int i=0;i<30;i++) Earn(c);
        Check(Level(c)>100 && Level(c)<100.3f,$"30 repairs from 99 -> {Level(c):R}");
        Near(c.GetSkillLevel("mechanical".ToIdentifier()),Level(c),"effective and base levels agree");
        Reload(c);
        var direct=new Skill("modded".ToIdentifier(),99);
        direct.IncreaseSkill(2,false);
        Near(direct.Level,101,"custom skill crosses default cap via Skill.IncreaseSkill");
        direct.IncreaseSkill(-0.25f,false);
        Near(direct.Level,100.75f,"fixed loss above vanilla cap");
        c=Make(100);
        Earn(c);
        Near(Level(c),100.04f,"first natural award at 100");
        Plugin.Local.Above100Multiplier=0.25f;
        c=Make(99.99f);
        Earn(c);
        Near(Level(c),99.99f+40/MathF.Pow(99.99f,1.5f),"threshold crossing uses starting level");
        float crossed=Level(c);
        Earn(c);
        Near(Level(c),crossed+10/MathF.Pow(crossed,1.5f),"next award uses above-100 rate");
        Plugin.Local.Above100Multiplier=1f;
        var campaign=GameMain.GameSession.GameMode;
        GameMain.GameSession.GameMode=null;
        c=Make(100);
        Earn(c,SkillSettings.Current.SkillIncreasePerRepair);
        Near(Level(c),100.2f,"non-campaign 5x source rate retained once");
        GameMain.GameSession.GameMode=campaign;
        c=Make(200);
        Earn(c);
        Near(Level(c),200+40/MathF.Pow(200,1.5f),"level 200, vanilla divisor");
        c=Make(10000);
        for(int i=0;i<10;i++) Earn(c);
        Reload(c);
        for(int i=0;i<10;i++) Earn(c);
        Check(Level(c)>10000,$"twenty sub-float repair awards straddling save -> {Level(c):R}");
        c=Make(50000);
        for(int i=0;i<1200;i++) Earn(c);
        Check(Level(c)>50000,$"1200 repairs at 50,000 -> {Level(c):R}");
        var s=Plugin.Local=new Settings { DiminishingReturns=false };
        c=Make(100);
        Earn(c);
        Near(Level(c),102,"no divisor, default maxGain retained");
        c.Info.ApplySkillGain("mechanical".ToIdentifier(),40,false,0.5f);
        Near(Level(c),102.5f,"source-specific award limit");
        s.GlobalMultiplier=0.01f;
        s.Above100Multiplier=0.25f;
        s.MechanicalMultiplier=1.5f;
        c=Make(100);
        Earn(c);
        Near(Level(c),100.0075f,"global x above-100 x skill once");
        s.GlobalMultiplier=10;
        c=Make(80);
        Earn(c,0.5f);
        Near(Level(c),87.5f,"10x below threshold");
        c.Info.SetSkillLevel("mechanical".ToIdentifier(),303.625f);
        Near(Level(c),303.625f,"assignment unchanged");
        Reload(c);
        c.Info.IncreaseSkillLevel("mechanical".ToIdentifier(),3,true);
        Near(Level(c),306.625f,"fixed talent reward untouched");
        c.Info.ApplySkillGain("mechanical".ToIdentifier(),40,true);
        Near(Level(c),306.625f+40/MathF.Pow(306.625f,1.5f),"ability proportional reward uses native formula");
        c.Info.SetSkillLevel("modded".ToIdentifier(),500.375f);
        Near(Level(c,"modded"),500.375f,"new custom assignment");
        Earn(c,0.5f,"modded");
        Near(Level(c,"modded"),501.625f,"custom global and above-100 rates");
        s.MaximumSkillLevel=125;
        c=Make(124.9f,talent:true);
        Earn(c);
        Near(Level(c),125,"cap beats talent cap");
        s.MaximumSkillLevel=101;
        Earn(c);
        Near(Level(c),125,"lower cap preserves earned levels");
        Reload(c);
        s.MaximumSkillLevel=3;
        Earn(c,2,"newskill");
        Near(Level(c,"newskill"),3,"first gain of missing skill capped");
        s.EnableSkillUncap=false;
        c=Make(99);
        Earn(c);
        Near(Level(c),100,"vanilla cap");
        c=Make(199,talent:true);
        Earn(c);
        Near(Level(c),200,"native talent cap");
        s=Plugin.Local=new Settings { GlobalMultiplier=2, DiminishingReturns=false };
        c=Make(199.75f,talent:true);
        c.ChangeStat(StatTypes.SkillGainSpeed,0.5f);
        c.ChangeStat(StatTypes.MechanicalSkillGainSpeed,1f);
        c.ChangeStat(StatTypes.ExtraLevelGain,1);
        Earn(c,0.25f);
        Near(Level(c),202.25f,"native gain stats and +1 ExtraLevelGain once");
        s.GlobalMultiplier=0;
        Earn(c);
        Near(Level(c),202.25f,"zero rate");
        c=Make(100);
        Earn(c,-40);
        Near(Level(c),99.96f,"loss unaffected by zero rate or disabled divisor");
        foreach (var id in new[]{"helm","mechanical","electrical","weapons","medical","farming","hospitality"})
        {
            Plugin.Local=new Settings { DiminishingReturns=false };
            typeof(Settings).GetProperty(char.ToUpperInvariant(id[0])+id[1..]+"Multiplier").SetValue(Plugin.Local,0.25f);
            c=Make(220,id,job:"customjob");
            Earn(c,1,id);
            Near(Level(c,id),220.25f,id+" per-skill rate and custom job");
            Earn(c,1,"another");
            Near(Level(c,"another"),1,id+" rate isolated");
        }
        Plugin.Local=new Settings();
        c=Make(220,"hospitality");
        Set(c.Info,"character",null);
        Earn(c,40,"hospitality");
        Check(Level(c,"hospitality")>220,"DLC-style NPC without a live character");
    }

    public static void Run(string game,string root,bool quality,bool qualityFirst)
    {
        var h=new Harmony(Plugin.Owner);
        var fixture=new Harmony("skillsunbound.tests");
        var native=new SkillSettings(XElement.Load(Path.Combine(game,"Content","SkillSettings.xml")),null);
        SkillSettings.Prefabs.Add(native,false);
        foreach(string name in new[]{"mechanic","customjob"})
            JobPrefab.Prefabs.Add(new JobPrefab(new ContentXElement(null,XElement.Parse($"<Job identifier='{name}'><Skills><Skill identifier='mechanical' level='30' primary='true'/></Skills><ItemSet/></Job>")),null),false);
        GameMain.GameSession=Bare<GameSession>();
#if SERVER
        GameMain.GameSession.GameMode=Bare<MultiPlayerCampaign>();
        GameMain.Server=Bare<GameServer>();
        fixture.Patch(AccessTools.Method(typeof(GameServer),"CreateEntityEvent"),prefix:new HarmonyMethod(typeof(Tests),nameof(Capture)));
#else
        GameMain.GameSession.GameMode=Bare<SinglePlayerCampaign>();
#endif
        try
        {
            Check(native.SkillIncreasePerRepair==40 && native.SkillIncreaseExponent==1.5f,"installed campaign skill settings");
            if(qualityFirst)
            {
                SetupTurretTracking(fixture);
                Coexist(h,true);
                Console.WriteLine($"TOTAL {passed} cold-start assertions passed");
                return;
            }
            var c=Make(99.99f);
            Earn(c); Earn(c);
            Near(Level(c),100,"unpatched control");
            Progression.Install(h);
            Plugin.Active=true;
            using(var status=Plugin.CreateCommand())
            {
                Check(status.Names.Contains("su_status".ToIdentifier()) && !status.IsCheat &&
                    Plugin.Status().Contains(Plugin.Version) && Plugin.Status().Contains("cap=unlimited"),
                    "status command name, version, default cap");
#if CLIENT
                Check(!status.RelayToServer,"status runs locally on authorized clients");
#endif
            }
            Exercise();
            ExtraTests(root,fixture);
            WorkstationExtremes(game);
            SetupTurretTracking(fixture);
            CheckTracking("Skills alone");
            if (quality) Coexist(h);
            Console.WriteLine($"TOTAL {passed} assertions passed");
        }
        finally { Plugin.Active=false; TurretAim.Release(h); h.UnpatchSelf(); fixture.UnpatchSelf(); }
    }

    static void Coexist(Harmony su, bool qualityFirst=false)
    {
        var type=Type.GetType("QualityUnbound.QualityPlugin, QualityUnbound",true);
        var q=new Harmony(Progression.QualityOwner);
        var config=AccessTools.Field(type,"Config").GetValue(null);
        try
        {
            AccessTools.Method(type,"Install").Invoke(null,new object[]{q});
            AccessTools.Field(type,"Active").SetValue(null,true);
            AccessTools.Property(config.GetType(),"AllowUnverifiedMultiplayer").SetValue(config,true);
            if(qualityFirst)
            {
                Progression.Install(su);
                Plugin.Active=true;
                CheckTracking("Cold QU first");
                return;
            }
            Check(Progression.QualityPresent && Plugin.Status().Contains("superseded"),"Quality Unbound detected");
            foreach(var order in new[]{"SU first","QU first"})
            {
                if(order=="QU first"){TurretAim.Release(su); su.UnpatchSelf(); Progression.Install(su);}
                CheckTracking(order);
                Check(QualityAt200()==7,order+" QU extended crafting remains Q7 at 200");
                foreach(bool on in new[]{true,false})
                {
                    AccessTools.Property(config.GetType(),"EnableSkillUncap").SetValue(config,on);
                    Plugin.Local=new Settings{ GlobalMultiplier=2, DiminishingReturns=false };
                    var c=Make(200);
                    Earn(c,0.25f);
                    Near(Level(c),200.5f,$"{order}, QU uncap={on}, one increment");
                    Plugin.Local.EnableSkillUncap=false;
                    Earn(c,1);
                    Near(Level(c),200.5f,$"{order}, QU uncap={on}, SU off controls cap");
                    Plugin.Local.EnableSkillUncap=true;
                    Plugin.Local.MaximumSkillLevel=201;
                    Earn(c);
                    Near(Level(c),201,$"{order}, QU uncap={on}, SU custom cap");
                }
            }
            TurretAim.Release(su);
            su.UnpatchSelf();
            AccessTools.Property(config.GetType(),"EnableSkillUncap").SetValue(config,true);
            var only=Make(201);
            Earn(only);
            Check(Level(only)>201,"original QU skill patch resumes on SU unload");
            var high=Make(10000);
            for(int i=0;i<20;i++) Earn(high);
            Console.WriteLine($"QU alone after twenty repair awards at 10000: {Level(high):R}");
        }
        finally
        {
            AccessTools.Field(type,"Active").SetValue(null,false);
            type.Assembly.GetType("QualityUnbound.TurretAim")?.GetMethod("Release",
                BindingFlags.Static|BindingFlags.NonPublic)?.Invoke(null,new object[]{q});
            q.UnpatchSelf();
        }
    }
}
