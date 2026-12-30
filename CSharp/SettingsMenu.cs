using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Barotrauma.LuaCs.Data;

namespace SkillsUnbound;

// LuaCs entries are local editors. Pending changes never change the rules of a running game.
internal sealed class SettingsMenu : IDisposable
{
    private readonly List<Action> unsubscribe = new();
    private Settings pending;
    private bool restoring;

    internal SettingsMenu(Func<string, ISettingBase> lookup, Settings active, string path, Action<string> notify)
    {
        pending = active.Copy();
        try
        {
            Bind<bool>(nameof(Settings.EnableSkillUncap), s => s.EnableSkillUncap, (s,v) => s.EnableSkillUncap = v);
            Bind<int>(nameof(Settings.MaximumSkillLevel), s => s.MaximumSkillLevel, (s,v) => s.MaximumSkillLevel = v);
            Bind<int>(nameof(Settings.OutpostStockLimit), s => s.OutpostStockLimit, (s,v) => s.OutpostStockLimit = v);
            Bind<bool>(nameof(Settings.DiminishingReturns), s => s.DiminishingReturns, (s,v) => s.DiminishingReturns = v);
            Bind<bool>(nameof(Settings.DiagnosticLogging), s => s.DiagnosticLogging, (s,v) => s.DiagnosticLogging = v);
            // The stock float widget rounds to tenths. Use the 0.2.28 round-trip text approach.
            foreach (var property in Settings.Rates)
            {
                Bind<string>(property.Name,
                    s => ((float)property.GetValue(s)).ToString("R", CultureInfo.InvariantCulture),
                    (s,text) => property.SetValue(s, Settings.ParseRate(text)));
            }
        }
        catch { Dispose(); throw; }

        void Bind<T>(string name, Func<Settings,T> read, Action<Settings,T> set) where T : IEquatable<T>, IConvertible
        {
            if (lookup(name) is not ISettingBase<T> editor)
                throw new InvalidDataException("Missing setting " + name);
            T initial = read(pending);
            if (!initial.Equals(editor.Value) && !editor.TrySetValue(initial))
                throw new InvalidDataException("Invalid initial value for " + name);
            editor.OnValueChanged += Changed;
            unsubscribe.Add(() => editor.OnValueChanged -= Changed);

            void Changed(ISettingBase entry)
            {
                if (restoring) return;
                var next = pending.Copy();
                try
                {
                    set(next, editor.Value);
                    next.Save(path);
                }
                catch (Exception error)
                {
                    restoring = true;
                    try { editor.TrySetValue(read(pending)); }
                    finally { restoring = false; }
                    notify("Could not save " + name + ". " + error.Message);
                    return;
                }
                pending = next;
                if (name == nameof(Settings.DiagnosticLogging))
                {
                    active.DiagnosticLogging = next.DiagnosticLogging;
                    Diagnostics.Enable(next.DiagnosticLogging);
                    notify("Local diagnostics " + (next.DiagnosticLogging ? "enabled." : "disabled."));
                }
                else notify("Saved " + name + ". Restart to apply on this machine. Multiplayer uses server rules.");
            }
        }
    }

    public void Dispose()
    {
        foreach (var remove in unsubscribe) remove();
        unsubscribe.Clear();
    }
}
