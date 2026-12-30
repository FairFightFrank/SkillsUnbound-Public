using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using Barotrauma;
using Barotrauma.Items.Components;
using HarmonyLib;

namespace SkillsUnbound;

// One active transpiler across both assemblies. Skills Unbound takes
// priority after installing its XP hooks. An earlier JIT compilation of
// Turret.Update can otherwise inline vanilla ApplySkillGain and miss XP settings.
internal static class TurretAim
{
    const string RegistrySlot = "Barotrauma.Unbound.TurretAim.v1";
    static readonly MethodInfo Update = AccessTools.Method(typeof(Turret), nameof(Turret.Update),
        new[] { typeof(float), typeof(Camera) });
    static readonly MethodInfo Patch = AccessTools.Method(typeof(TurretAim), nameof(LimitAim));

    // Shared BCL types let each plugin run by itself in its own load context.
    // LuaCs runs these lifecycle callbacks on the game thread.
    static List<(string Id, Action<bool> Toggle)> Owners
    {
        get => (List<(string, Action<bool>)>)AppDomain.CurrentDomain.GetData(RegistrySlot);
        set => AppDomain.CurrentDomain.SetData(RegistrySlot, value);
    }

    internal static void Install(Harmony owner, bool ownsProgression)
    {
        var entries = Owners ?? new();
        if (entries.Exists(entry => entry.Id == owner.Id)) return;
        void Toggle(bool install)
        {
            if (install) owner.Patch(Update, transpiler: new HarmonyMethod(Patch));
            else owner.Unpatch(Update, Patch);
        }
        if (entries.Count == 0 || ownsProgression)
        {
            if (entries.Count > 0) entries[0].Toggle(false);
            try { Toggle(true); }
            catch
            {
                if (entries.Count > 0) entries[0].Toggle(true);
                throw;
            }
            entries.Insert(0, (owner.Id, Toggle));
        }
        else entries.Add((owner.Id, Toggle));
        Owners = entries;
    }

    internal static void Release(Harmony owner)
    {
        var entries = Owners;
        if (owner == null || entries == null) return;
        int index = entries.FindIndex(entry => entry.Id == owner.Id);
        if (index < 0) return;
        if (index == 0) entries[0].Toggle(false);
        entries.RemoveAt(index);
        if (entries.Count == 0) Owners = null;
        else if (index == 0) entries[0].Toggle(true);
    }

    static IEnumerable<CodeInstruction> LimitAim(IEnumerable<CodeInstruction> instructions)
    {
        var code = new List<CodeInstruction>(instructions);
        var score = AccessTools.Method(typeof(ItemComponent), nameof(ItemComponent.DegreeOfSuccess),
            new[] { typeof(Character) });
        int at = score == null ? -1 : code.FindIndex(op => op.Calls(score));
        var stiffness = AccessTools.PropertyGetter(typeof(Turret), nameof(Turret.SpringStiffnessHighSkill));
        // Leave unfamiliar layouts alone. Never change the global skill or
        // DegreeOfSuccess itself, which other systems also use.
        if (stiffness == null || at < 0 || code.FindLastIndex(op => op.Calls(score)) != at ||
            code.FindIndex(op => op.Calls(stiffness)) <= at)
        {
            DebugConsole.AddWarning("Unbound: Unrecognized turret aiming code. Skipping the aiming limit.");
            return code;
        }
        // Preserve vanilla's low-skill curve. One is the turret's own
        // high-skill endpoint for stiffness, damping and rotation speed.
        code.Insert(at + 1, new CodeInstruction(OpCodes.Ldc_R4, 1f));
        code.Insert(at + 2, CodeInstruction.Call(typeof(MathF), nameof(MathF.Min),
            new[] { typeof(float), typeof(float) }));
        return code;
    }
}
