using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Xml.Linq;
using Barotrauma;
using Barotrauma.Items.Components;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Settings = SkillsUnbound.Settings;
using Plugin = SkillsUnbound.Plugin;

// Measurements for gameplay systems which consume the full effective skill.
// No gameplay patches from Quality Unbound are active during these checks.
public static partial class Tests
{
    // Evaluate the installed DLC's per-tick amounts before inventory limits,
    // production schedules, and other downstream economy rules.
    static void WorkstationExtremes(string game)
    {
        string dlc=Path.Combine(game,"DLC","Home & Harbor");
#if SERVER
        const string file="HomeAndHarborServer.dll";
#else
        const string file="HomeAndHarborClient.dll";
#endif
        string path=Path.Combine(dlc,"Windows","net8.0",file);
        if(!File.Exists(path))
        {
            Console.WriteLine("SKIP Home & Harbor workstation tests (DLC unavailable)");
            return;
        }
        var asm=Assembly.LoadFrom(path);
        Type Find(string name) => asm.GetType("HomeAndHarbor."+name,true);
        var xml=XElement.Load(Path.Combine(dlc,"Content","Items","Workstations.xml"));
        var type=Find("ResourceGenerator+ProducedResource");
        var parse=AccessTools.Method(type,"FromXml");
        var scale=AccessTools.Method(type,"GetScaledAmount");
        var resourceManager=Find("ResourceManager");
        var manager=RuntimeHelpers.GetUninitializedObject(resourceManager);
        var field=AccessTools.Field(resourceManager,"ResourcesByIdentifier");
        var resources=(IDictionary)Activator.CreateInstance(field.FieldType);
        field.SetValue(manager,resources);
        foreach(string id in new[]{"productionquantity","currentpopulation"})
        {
            var resource=RuntimeHelpers.GetUninitializedObject(Find("Resources.SimpleResource"));
            AccessTools.Field(Find("Resource"),"<StaticAmount>k__BackingField").SetValue(resource,10f);
            resources.Add(id.ToIdentifier(),resource);
        }
        void Measure(string station, float at100, float atMillion)
        {
            var item=xml.Descendants("Item").Single(x=>(string)x.Attribute("identifier")==station);
            var row=item.Descendants("ProducedResource").First();
            var resource=parse.Invoke(null,new object[]{row,station});
            float Amount(float skill) => (float)scale.Invoke(resource,new object[]{skill,manager});
            Near(Amount(100),at100,station+" at 100");
            Near(Amount(1000000),atMillion,station+" at one million",0.01f);
        }
        Measure("storefrontworkstation",20,20);
        Measure("hrworkstation",2.5f,20000.5f);
        Measure("doctorsworkstation",3,25000.5f);
        Measure("mechanicsworkstation",4,30001);
        Measure("electriciansworkstation",0.4f,3000.1f);
        Measure("fisherworkstation",4,20002);
    }

    static bool HeldTool(ref System.Collections.Generic.IEnumerable<Item> __result)
    {
        __result=new[]{wrench};
        return false;
    }
    static float lastThrust;
    static bool CaptureThrust(Vector2 __0) { lastThrust=__0.Length(); return false; }

    static void SkillExtremes(Harmony fixture,Item machine,Repairable repair)
    {
        Plugin.Local=new Settings();
        string[] ids={"helm","mechanical","electrical","weapons","medical","farming","hospitality"};
        foreach(string id in ids)
        {
            var crew=Make(1000000,id,job:"customjob");
            Reload(crew,id);
            Near(crew.GetSkillLevel(id.ToIdentifier()),1000000,id+" effective skill after reload");
        }

        // Keep the engine's force calculation and intercept only the physics submission.
        var skip=new HarmonyMethod(typeof(Tests),nameof(Skip));
        fixture.Patch(AccessTools.Method(typeof(Submarine),"ApplyForce",new[]{typeof(Vector2)}),
            prefix:new HarmonyMethod(typeof(Tests),nameof(CaptureThrust)));
        foreach(string name in new[]{"UpdateAITargets","UpdatePropellerDamage","UpdateAnimation","EmitParticles"})
        {
            var method=typeof(Engine).GetMethod(name,System.Reflection.BindingFlags.Instance|
                System.Reflection.BindingFlags.Public|System.Reflection.BindingFlags.NonPublic);
            if(method!=null) fixture.Patch(method,prefix:skip);
        }
        var engine=Bare<Engine>();
        var hull=Bare<Submarine>();
        Set(engine,"item",machine);
        Set(machine,"<Submarine>k__BackingField",hull);
        Set(engine,"force",100f);
        Set(engine,"targetForce",100f);
        Set(engine,"maxForce",100f);
        Init(engine,"statusEffectLists","powerOuts");
        Set(machine,"hasStatusEffectsOfType",new bool[64]);
        var fabricator=Bare<Fabricator>();
        Set(fabricator,"item",machine);
        fabricator.SkillRequirementMultiplier=1;
        fabricator.FabricationSpeed=1;
        var recipe=new FabricationRecipe(new ContentXElement(null,XElement.Parse(
            "<Fabricate requiredtime='100'><RequiredSkill identifier='mechanical' level='55'/></Fabricate>")),
            "su_product".ToIdentifier());
        var gene=Bare<GeneticMaterial>();
        Init(gene,"RequiredSkills");
        Set(gene,"item",machine);
        gene.RequiredSkills.Add(new Skill("medical".ToIdentifier(),30));
        var gun=Bare<RangedWeapon>();
        Init(gun,"RequiredSkills");
        Set(gun,"item",machine);
        gun.RequiredSkills.Add(new Skill("weapons".ToIdentifier(),50));
        gun.Spread=2; gun.UnskilledSpread=10;
        float baseline=0;
        foreach(int level in new[]{100,150,155,200,205,1000,3000,10000,1000000})
        {
            Set(machine,"condition",100f);
            var pilot=Make(level,"helm");
            Set(engine,"User",pilot);
            lastThrust=float.NaN;
            engine.Update(1f/60,null);
            Check(float.IsFinite(lastThrust) && lastThrust>0,"finite thrust at Helm "+level);
            if(level==100) baseline=lastThrust;
            var ratio=lastThrust/baseline;
            var time=fabricator.GetRequiredTime(recipe,Make(level));
            var taint=gene.GetTaintedProbabilityOnRefine(gene,Make(level,"medical"));
            var spread=gun.GetSpread(Make(level,"weapons"));
            Console.WriteLine($"MEASURE skill={level} thrustRatio={ratio:R} seconds={time:R} taint={taint:R} spreadRad={spread:R}");
            Check(float.IsFinite(time) && time>0 && taint>=0 && taint<=1 && float.IsFinite(spread) && spread>=0,
                  "fabrication, genetic refinement and spread at "+level);
            if(level>=155) Near(time,50,"native fabrication time floor at "+level);
            if(level>=200) Near(taint,0,"pristine sample refinement at "+level);
            if(level>=150) Near(spread,MathHelper.ToRadians(2),"skilled spread at "+level);
            if(level==1000000) Near(ratio,75.25f,"Helm thrust relative to level 100",0.001f);
        }
        Set(machine,"<Submarine>k__BackingField",null);
#if SERVER
        // Partial repairs notify the server's karma service, which has no players here.
        Set(GameMain.Server,"<KarmaManager>k__BackingField",Bare<KarmaManager>());
        fixture.Patch(AccessTools.Method(typeof(KarmaManager),nameof(KarmaManager.OnItemRepaired)),prefix:skip);
#endif
        fixture.Patch(AccessTools.PropertyGetter(typeof(Character),nameof(Character.HeldItems)),
            prefix:new HarmonyMethod(typeof(Tests),nameof(HeldTool)));
        repair.FixDurationLowSkill=25;
        repair.FixDurationHighSkill=5;
        repair.SkillRequirementMultiplier=1;
        foreach(string id in new[]{"mechanical","electrical"})
        {
            repair.RequiredSkills.Clear();
            repair.RequiredSkills.Add(new Skill(id.ToIdentifier(),55));
            foreach(int level in new[]{100,155,200,204,205,206,3000,1000000})
            {
                var tech=Make(level,id);
                Set(repair,"<CurrentFixer>k__BackingField",tech);
                Set(tech,"_selectedItem",machine);
                Set(repair,"currentFixerAction",Repairable.FixActions.Repair);
                Set(repair,"currentRepairItem",wrench);
                Set(repair,"wasBroken",true);
                machine.Condition=20f;
                repair.Update(1f/60,null);
                float value=machine.Condition;
                Console.WriteLine($"REPAIR {id}={level} frame1={value:R}");
                Check(level<205 ? value<100 : value==100, id+" first-tick repair threshold at "+level);
                Check(float.IsFinite(value) && value>20 && value<=100,id+" repairs at "+level);
            }
        }
    }
}
