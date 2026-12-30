using System;
using System.Collections.Immutable;
using System.Xml.Linq;
using Barotrauma;
using Barotrauma.Items.Components;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Plugin=SkillsUnbound.Plugin;
using Settings=SkillsUnbound.Settings;

public static partial class Tests
{
    static FabricationRecipe qualityRecipe;

    static int QualityAt200()
    {
        var method=AccessTools.Method(typeof(Fabricator),"GetFabricatedItemQuality");
        var result=(Fabricator.QualityResult)method.Invoke(null,new object[]{qualityRecipe,Make(200)});
        return result.Quality;
    }

    // Drive the native update, including its Weapons XP award, with the cursor still.
    static void SetupTurretTracking(Harmony fixture)
    {
        var skip=new HarmonyMethod(typeof(Tests),nameof(Skip));
        fixture.Patch(AccessTools.Method(typeof(Item),"SendSignal",new[]{typeof(string),typeof(string)}),prefix:skip);
#if CLIENT
        fixture.Patch(AccessTools.Method(typeof(Turret),"UpdateProjSpecific"),prefix:skip);
#endif
    }

    static void CheckTracking(string label)
    {
        var update=AccessTools.Method(typeof(Turret),nameof(Turret.Update));
        int count=0;
        foreach(var patch in Harmony.GetPatchInfo(update).Transpilers)
            if(patch.owner==Plugin.Owner || patch.owner==SkillsUnbound.Progression.QualityOwner) count++;
        Check(count==1,label+" single aiming patch");

        Plugin.Local=new Settings { DiminishingReturns=false, WeaponsMultiplier=2 };
        var user=Make(3000,"weapons");
        var item=Bare<Item>();
        Set(item,"hasStatusEffectsOfType",new bool[64]);
        var gun=Bare<Turret>();
        Init(gun,"activeProjectiles","statusEffectLists","RequiredSkills");
        Set(gun,"item",item);
        Set(gun,"_user",user);
        Set(gun,"resetUserTimer",30f);
        Set(gun,"minRotation",MathF.PI);
        Set(gun,"maxRotation",MathF.Tau);
        Set(gun,"barrelRotation",4.5f);
        Set(gun,"targetRotation",5f);
        gun.RequiredSkills.Add(new Skill("weapons".ToIdentifier(),50));
        gun.SpringStiffnessLowSkill=2; gun.SpringStiffnessHighSkill=50;
        gun.SpringDampingLowSkill=0.5f; gun.SpringDampingHighSkill=10;
        gun.RotationSpeedLowSkill=1; gun.RotationSpeedHighSkill=8;
        float worst=0;
        for(int i=0;i<600;i++)
        {
            gun.Update(1f/60,null);
            if(i>=480) worst=Math.Max(worst,Math.Abs(gun.BarrelRotation-5f));
        }
        Near(worst,0,label+" stationary coilgun aim at Weapons 3000");
        Near(Level(user,"weapons"),3002,label+" ten seconds of double Weapons XP",0.001f);
        Check(gun.DegreeOfSuccess(user)>15,label+" unclamped skill outside aiming");
    }

    static void Gameplay(Harmony fixture)
    {
        Plugin.Local=new Settings();
        var c=Make(99.99f,"helm");
        var sub=Bare<Submarine>();
        var hull=Bare<SubmarineBody>();
        var physics=Bare<PhysicsBody>();
        var body=Bare<FarseerPhysics.Dynamics.Body>();
        Set(body,"_linearVelocity",new Vector2(3,0));
        Set(physics,"<FarseerBody>k__BackingField",body);
        Set(hull,"Body",physics);
        Set(sub,"subBody",hull);
        Init(sub,"ConnectedDockingPorts");
        var steering=Bare<Steering>();
        Set(steering,"controlledSub",sub);
        Set(steering,"targetVelocity",new Vector2(100,0));
        var steer=(Action<Character,float>)AccessTools.Method(typeof(Steering),"IncreaseSkillLevel").CreateDelegate(typeof(Action<Character,float>),steering);
        for(int i=0;i<3600;i++) steer(c,1f/60f);
        Near(Level(c,"helm"),100.026f,"native Steering 3600 frames from 99.99",0.0001f);
        Reload(c,"helm");
        c=Make(500,"helm");
        for(int i=0;i<3600;i++) steer(c,1f/60f);
        Near(Level(c,"helm"),500.00323f,"sub-float Steering awards at 500",0.00005f);
        Fabricate(fixture);
        Repair(fixture);
    }

    // Do not spawn an item or drive the UI. Execute the real recipe checks, talent calls,
    // loop over required skills and XP awards in Fabricate.
    static void Fabricate(Harmony fixture)
    {
        var c=Make(100);
        c.Info.SetSkillLevel("medical".ToIdentifier(),200);
        Plugin.Local=new Settings{GlobalMultiplier=2, MedicalMultiplier=0.25f};
        var output=Bare<ItemPrefab>();
        Set(output,"Identifier","su_product".ToIdentifier());
        Set(output,"health",100f);
        Set(output,"maxStackSize",8);
        Set(output,"tags",ImmutableHashSet<Identifier>.Empty);
        Set(output,"<ConfigElement>k__BackingField",new ContentXElement(null,XElement.Parse(
            "<Item identifier='su_product' tags='tool'><RepairTool/><Quality><QualityStat stattype='RepairSpeed' value='0.1'/></Quality></Item>")));
        ItemPrefab.Prefabs.Add(output,false);
        qualityRecipe=new FabricationRecipe(new ContentXElement(null,XElement.Parse(
            "<Fabricate><RequiredSkill identifier='mechanical' level='50'/></Fabricate>")),output.Identifier);
        Check(QualityAt200()==2,"native stacked crafting quality at skill 200 remains Q2");
        var recipe=new FabricationRecipe(new ContentXElement(null,XElement.Parse(
            "<Fabricate amount='0' quality='1'><RequiredSkill identifier='mechanical' level='50'/><RequiredSkill identifier='medical' level='30'/></Fabricate>")),output.Identifier);
        var machine=Bare<Fabricator>();
        var container=Bare<ItemContainer>();
        Set(container,"Inventory",Bare<ItemInventory>());
        foreach(string field in new[]{"inputContainer","outputContainer"}) Set(machine,field,container);
        Init(machine,"chosenIngredients","fabricationLimits","availableIngredients","usedIngredients","ingredientFlexibilityCache");
        Set(machine,"user",c);
        Set(machine,"fabricatedItem",recipe);
        var skip=new HarmonyMethod(typeof(Tests),nameof(Skip));
        fixture.Patch(AccessTools.Method(typeof(Fabricator),"RefreshAvailableIngredients"),prefix:skip);
        fixture.Patch(AccessTools.Method(typeof(Fabricator),"CancelFabricating"),prefix:skip);
        AccessTools.Method(typeof(Fabricator),"Fabricate").Invoke(machine,null);
        Near(Level(c),100.2f,"Fabricator.Fabricate mechanical XP");
        Near(Level(c,"medical"),200+30/MathF.Pow(200,1.5f),"Fabricator.Fabricate medical XP");
    }

    static Item wrench;
    static bool Tool(ref Item __result) { __result=wrench; return false; }
    static void Repair(Harmony fixture)
    {
        Plugin.Local=new Settings { GlobalMultiplier=1.5f };
        var c=Make(100);
        var item=Bare<Item>();
        var prefab=Bare<ItemPrefab>();
        Set(prefab,"Identifier","su_repair".ToIdentifier());
        Set(prefab,"health",100f);
        Set(item,"Prefab",prefab);
        Set(item,"condition",99f);
        Set(item,"<MaxCondition>k__BackingField",100f);
        Set(item,"healthMultiplier",1f);
        Set(item,"conditionMultiplierCampaign",1f);
        Set(item,"maxRepairConditionMultiplier",1f);
        Init(item,"components","componentsByType","allPropertyObjects","tags","<SerializableProperties>k__BackingField");
        Set(item,"OwnInventories",ImmutableArray<ItemInventory>.Empty);
        var repair=Bare<Repairable>();
        Set(repair,"item",item);
        Init(repair,"RequiredSkills");
        repair.RequiredSkills.Add(new Skill("mechanical".ToIdentifier(),25));
        Set(repair,"<CurrentFixer>k__BackingField",c);
        Set(c,"_selectedItem",item);
        Set(repair,"currentFixerAction",Repairable.FixActions.Repair);
        Set(repair,"wasBroken",true);
        wrench=Bare<Item>();
        Init(wrench,"components","componentsByType");
        Set(wrench,"Prefab",prefab);
        Set(repair,"currentRepairItem",wrench);
        fixture.Patch(AccessTools.Method(typeof(Repairable),"GetBestRepairItem"),prefix:new HarmonyMethod(typeof(Tests),nameof(Tool)));
        var skip=new HarmonyMethod(typeof(Tests),nameof(Skip));
        var yes=new HarmonyMethod(typeof(Tests),nameof(Yes));
        fixture.Patch(AccessTools.Method(typeof(Repairable),"UpdateFixAnimation"),prefix:skip);
        fixture.Patch(AccessTools.Method(typeof(Repairable),"StopRepairing"),prefix:skip);
        fixture.Patch(AccessTools.Method(typeof(ItemComponent),"HasRequiredItems"),prefix:yes);
        fixture.Patch(AccessTools.Method(typeof(Character),"CanInteractWith",new[]{typeof(Item),typeof(bool)}),prefix:yes);
        fixture.Patch(AccessTools.Method(typeof(AchievementManager),"OnItemRepaired"),prefix:skip);
#if CLIENT
        fixture.Patch(AccessTools.Method(typeof(Repairable),"UpdateProjSpecific"),prefix:skip);
        fixture.Patch(AccessTools.Method(typeof(Item),"SetActiveSpriteProjSpecific"),prefix:skip);
#endif
        repair.Update(1f/60,null);
        Near(item.Condition,100,"native repair completed");
        Near(Level(c),100.06f,"Repairable.Update completion XP");
        var probe=new Harmony("skillsunbound.tests.extremes");
        var old=Plugin.Local;
        try { SkillExtremes(probe,item,repair); }
        finally { Plugin.Local=old; probe.UnpatchSelf(); }
    }
}
