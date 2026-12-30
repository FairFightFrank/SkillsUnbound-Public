using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Xml.Linq;
using Barotrauma;
using HarmonyLib;

namespace SkillsUnbound;

internal static class Progression
{
    internal const string QualityOwner = "qualityunbound.prototype.v1";
    private static readonly MethodInfo Increase = AccessTools.Method(typeof(Skill), nameof(Skill.IncreaseSkill));
    private const string ResidualAttribute = "suRemainder";
    private sealed class Fraction { internal float Level; internal double Remainder; }
    private static readonly ConditionalWeakTable<Skill, Fraction> fractions = new();

    internal static bool QualityPresent => Harmony.GetPatchInfo(Increase)?.Prefixes.Any(
        p => p.owner == QualityOwner && p.PatchMethod.Name == "SkillGain") == true;

    internal static void Install(Harmony h)
    {
        HarmonyMethod Hook(string name) => new(typeof(Progression), name);
        // This Harmony build still invokes later prefixes when the original is skipped.
        // Run before QU and consume the increment. Unloading restores QU automatically.
        var cap = Hook(nameof(ApplyIncrement));
        cap.priority = Priority.Last;
        cap.before = new[] { QualityOwner };
        h.Patch(Increase, prefix: cap);
        h.Patch(AccessTools.Method(typeof(CharacterInfo), nameof(CharacterInfo.ApplySkillGain)),
            transpiler: Hook(nameof(NaturalAwards)));
        h.Patch(AccessTools.Method(typeof(Job), nameof(Job.Save)), postfix: Hook(nameof(SaveFractions)));
        h.Patch(AccessTools.Constructor(typeof(Job), new[] { typeof(ContentXElement) }), postfix: Hook(nameof(LoadFractions)));
        TurretAim.Install(h, ownsProgression: true);
    }

    // Keep native per-source limits, talent processing, notifications and the distinction
    // between proportional XP and fixed rewards. Refuse ambiguous future game layouts.
    private static IEnumerable<CodeInstruction> NaturalAwards(IEnumerable<CodeInstruction> instructions)
    {
        var pow = AccessTools.Method(typeof(MathF), nameof(MathF.Pow), new[] { typeof(float), typeof(float) });
        var min = AccessTools.Method(typeof(Math), nameof(Math.Min), new[] { typeof(float), typeof(float) });
        int divisors = 0, awards = 0;
        foreach (var op in instructions)
        {
            yield return op;
            if (op.Calls(pow))
            {
                divisors++;
                yield return new CodeInstruction(OpCodes.Ldarg_2);
                yield return new CodeInstruction(OpCodes.Ldarg_3);
                yield return CodeInstruction.Call(typeof(Progression), nameof(Divisor));
            }
            if (op.Calls(min))
            {
                awards++;
                yield return new CodeInstruction(OpCodes.Ldarg_0);
                yield return new CodeInstruction(OpCodes.Ldarg_1);
                yield return new CodeInstruction(OpCodes.Ldarg_3);
                yield return CodeInstruction.Call(typeof(Progression), nameof(Scale));
            }
        }
        if (divisors != 1 || awards != 1)
            throw new InvalidOperationException("Unsupported ApplySkillGain layout. Cannot safely apply XP rates.");
    }

    private static float Divisor(float native, float baseGain, bool ability) =>
        Plugin.Authority && !ability && baseGain > 0 && !Plugin.Local.DiminishingReturns ? 1f : native;

    private static float Scale(float native, CharacterInfo info, Identifier id, bool ability)
    {
        if (!Plugin.Authority || ability || native <= 0 || id.IsEmpty) return native;
        var rules = Plugin.Local;
        Skill skill = info.Job.GetSkill(id);
        // Vanilla creates a missing skill at the raw amount, bypassing Skill.IncreaseSkill.
        // Seed it only on the natural path so first awards respect caps, even with talents.
        if (skill == null) info.Job.IncreaseSkillLevel(id, 0, false);
        double rate = (double)rules.GlobalMultiplier * rules.Rate(id);
        if (skill?.Level >= 100) rate *= rules.Above100Multiplier;
        return (float)Math.Min(float.MaxValue, native * rate);
    }

    private static bool ApplyIncrement(Skill __instance, ref float value, bool canIncreasePastDefaultMaximumSkill, bool __runOriginal)
    {
        if (!Plugin.Active) return true;
        float amount = value;
        value = 0f;
        if (__runOriginal && Plugin.Authority) Add(__instance, amount, canIncreasePastDefaultMaximumSkill);
        return false;
    }

    private static void Add(Skill __instance, float value, bool canIncreasePastDefaultMaximumSkill)
    {
        float level = __instance.Level;
        if (!float.IsFinite(value) || !float.IsFinite(level) || value == 0) return;
        float limit = Plugin.Local.Limit(canIncreasePastDefaultMaximumSkill);
        if (value < 0)
        {
            fractions.Remove(__instance);
            __instance.Level = Math.Max(0, level + value);
            return;
        }
        if (level >= limit) return;

        // Keep sub-ULP gains such as one frame at the helm. Work in deltas so
        // even an award below double precision at the current level can accumulate.
        var part = fractions.GetOrCreateValue(__instance);
        double delta = value + (part.Level == level ? part.Remainder : 0d);
        float next = Math.Clamp((float)(level + delta), 0, limit);
        part.Level = next;
        part.Remainder = next >= limit ? 0 : delta - ((double)next - level);
        __instance.Level = next;
        Diagnostics.Gain(__instance.Identifier, level, value, next);
    }

    private static void SaveFractions(Job __instance, XElement __result)
    {
        if (!Plugin.Authority || __result == null) return;
        foreach (var element in __result.Elements("skill"))
        {
            var skill = __instance.GetSkill(((string)element.Attribute("identifier") ?? "").ToIdentifier());
            if (skill != null && fractions.TryGetValue(skill, out var part) &&
                part.Level == skill.Level && part.Remainder != 0)
                element.SetAttributeValue(ResidualAttribute, part.Remainder);
        }
    }

    private static void LoadFractions(Job __instance, ContentXElement element)
    {
        if (!Plugin.Authority) return;
        foreach (var node in element.Elements())
        {
            if (node.NameAsIdentifier() != "skill" ||
                !double.TryParse(node.GetAttributeString(ResidualAttribute, ""), NumberStyles.Float,
                    CultureInfo.InvariantCulture, out double remainder) || !double.IsFinite(remainder)) continue;
            var skill = __instance.GetSkill(node.GetAttributeIdentifier("identifier", ""));
            if (skill == null || !float.IsFinite(skill.Level) ||
                Math.Abs(remainder) > (MathF.BitIncrement(skill.Level) - skill.Level) * 0.5d) continue;
            var part = fractions.GetOrCreateValue(skill);
            part.Level = skill.Level;
            part.Remainder = remainder;
        }
    }
}
