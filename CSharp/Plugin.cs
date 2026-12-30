using System;
using System.IO;
using Barotrauma;
using Barotrauma.LuaCs;
using Barotrauma.LuaCs.Data;
using HarmonyLib;
using Microsoft.Xna.Framework;

namespace SkillsUnbound;

public sealed class Plugin : IAssemblyPlugin
{
    internal const string Version = "0.1.3";
    internal const string Owner = "skillsunbound.progression.v1";
    internal static Settings Local = new();
    internal static bool Active;
    internal static bool Authority => Active && GameMain.NetworkMember?.IsClient != true;
    private Harmony harmony;
    private SettingsMenu menu;
    private DebugConsole.Command status;
    public IConfigService ConfigService { get; set; }
    public IPluginManagementService PluginService { get; set; }

    private static void Log(string message) => LuaCsLogger.Log("[Skills Unbound] " + message);
    public void PreInitPatching() { }
    public void OnLoadCompleted()
    {
        OutpostStock.Install(harmony,()=>Local.OutpostStockLimit);
        Diagnostics.Write(Status());
    }

    public void Initialize()
    {
        if (Active) throw new InvalidOperationException("Skills Unbound is already loaded. Enable only one copy.");
        if (ConfigService == null || PluginService == null || !PluginService.TryGetPackageForPlugin<Plugin>(out ContentPackage package))
            throw new InvalidOperationException("LuaCs settings service unavailable.");
        bool development = string.Equals(Path.GetFileName(Path.TrimEndingDirectorySeparator(package.Dir)),
            "SkillsUnboundDev", StringComparison.OrdinalIgnoreCase);
        string directory = Path.Combine("Data", "Mods", development ? "SkillsUnboundDev" : "SkillsUnbound");
        string path = Path.Combine(directory, "Config.json");
#if SERVER
        // A dedicated server has its own JSON. Only the game's Host Server
        // process shares its local menu settings with the hosting player.
        bool useMenu = IsHosted(GameMain.Instance?.CommandLineArgs);
#else
        const bool useMenu = true;
#endif
        Local = Settings.LoadSession(path, development, useMenu, Log);
        harmony = new Harmony(Owner);
        try
        {
            Diagnostics.DirectoryPath = Path.Combine(directory, "Logs");
            Diagnostics.Enable(Local.DiagnosticLogging);
            menu = new SettingsMenu(name => ConfigService.TryGetConfig<ISettingBase>(package, name, out var setting)
                ? setting : null, Local, path, Log);
            Progression.Install(harmony);
            ServerRules.Start(harmony);
            status = CreateCommand();
            DebugConsole.Commands.Add(status);
            Active = true;
            Log(Version + " loaded. Use su_status to inspect the active rules.");
        }
        catch { Dispose(); throw; }
    }

    internal static bool IsHosted(string[] args) => args != null &&
        Array.Exists(args, arg => string.Equals(arg, "-ownerkey", StringComparison.OrdinalIgnoreCase));

    internal static DebugConsole.Command CreateCommand()
    {
        var command = new DebugConsole.Command("su_status", "su_status - show Skills Unbound rules and compatibility",
            _ => DebugConsole.NewMessage(Status(), Color.LightGreen), null);
#if CLIENT
        command.RelayToServer = false;
#endif
        return command;
    }

    internal static string Status()
    {
        string role = Authority ? GameMain.NetworkMember == null ? "singleplayer" : "server" : "client";
        var settings = Authority ? Local : ServerRules.Current;
        string quality = Progression.QualityPresent ? "Quality Unbound detected (skill patch superseded)" : "no Quality Unbound skill patch";
        return $"Skills Unbound {Version} | active={Active} | {role} | {quality}\n" +
            (settings?.Summary() ?? "Awaiting matching server rules. Local XP rates are inactive.") +
            $"\nLocal diagnostics={Diagnostics.Enabled} | Native skill sync | Apply and restart for gameplay changes.";
    }

    public void Dispose()
    {
        if (harmony == null) return;
        Active = false;
        if (status != null) { DebugConsole.Commands.Remove(status); status.Dispose(); }
        menu?.Dispose();
        OutpostStock.Release(harmony);
        TurretAim.Release(harmony);
        harmony.UnpatchSelf();
        harmony = null;
        ServerRules.Stop();
        Diagnostics.Enable(false);
    }
}
