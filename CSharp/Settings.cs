using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using Barotrauma;

namespace SkillsUnbound;

internal sealed class Settings
{
    public bool EnableSkillUncap { get; set; } = true;
    public int OutpostStockLimit { get; set; } = 100;
    public int MaximumSkillLevel { get; set; } = 0;
    public float GlobalMultiplier { get; set; } = 1.0f;
    public float Above100Multiplier { get; set; } = 1.0f;
    public bool DiminishingReturns { get; set; } = true;
    public float HelmMultiplier { get; set; } = 1.0f;
    public float MechanicalMultiplier { get; set; } = 1.0f;
    public float ElectricalMultiplier { get; set; } = 1.0f;
    public float MedicalMultiplier { get; set; } = 1.0f;
    public float WeaponsMultiplier { get; set; } = 1.0f;
    public float FarmingMultiplier { get; set; } = 1.0f;
    public float HospitalityMultiplier { get; set; } = 1.0f;
    public bool DiagnosticLogging { get; set; } = false;

    internal static readonly PropertyInfo[] Rates = typeof(Settings).GetProperties()
        .Where(p => p.PropertyType == typeof(float)).ToArray();

    internal float Rate(Identifier id)
    {
        if (id == "helm") return HelmMultiplier;
        if (id == "mechanical") return MechanicalMultiplier;
        if (id == "electrical") return ElectricalMultiplier;
        if (id == "medical") return MedicalMultiplier;
        if (id == "weapons") return WeaponsMultiplier;
        if (id == "farming") return FarmingMultiplier;
        if (id == "hospitality") return HospitalityMultiplier;
        return 1f;
    }

    internal float Limit(bool talent) => !EnableSkillUncap
        ? (talent ? SkillSettings.Current.MaximumSkillWithTalents : Skill.DefaultMaximumSkill)
        : (MaximumSkillLevel == 0 ? float.MaxValue : MaximumSkillLevel);

    internal void Validate()
    {
        if (OutpostStockLimit < 1 || OutpostStockLimit > 10000) throw new ArgumentOutOfRangeException(nameof(OutpostStockLimit), "Choose 1 to 10000 physical items per outpost resource group.");
        if (MaximumSkillLevel < 0) throw new ArgumentException("Maximum skill must be zero or positive.");
        foreach (var property in Rates)
        {
            float rate = (float)property.GetValue(this);
            if (!float.IsFinite(rate) || rate < 0)
                throw new ArgumentException(property.Name + " must be finite and nonnegative.");
        }
    }

    internal Settings Copy() => (Settings)MemberwiseClone();

    internal static Settings Parse(string json)
    {
        var settings = JsonSerializer.Deserialize<Settings>(json) ?? throw new InvalidDataException("Empty settings.");
        settings.Validate();
        return settings;
    }

    internal static Settings Load(string path) => File.Exists(path) ? Parse(File.ReadAllText(path)) : new();

    internal static float ParseRate(string text)
    {
        if (!float.TryParse(text?.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out float rate)
            || !float.IsFinite(rate) || rate < 0)
            throw new FormatException("Enter a nonnegative multiplier such as 0.01 or 1.5.");
        return rate;
    }

    // LuaCs can save the main-menu editors before it loads our C# plugin. A menu
    // host starts a separate server process which must read those same local edits.
    internal static Settings LoadSession(string path, bool development, bool useMenu, Action<string> log)
    {
        bool hasJson = File.Exists(path);
        Settings result = Load(path);
        if (!useMenu) return result;
        string name = XmlConvert.EncodeLocalName(development ? "Skills Unbound Dev" : "Skills Unbound");
        string xml = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path)), "..", name, "SettingsData.xml");
        if (!File.Exists(xml) || hasJson && File.GetLastWriteTimeUtc(xml) <= File.GetLastWriteTimeUtc(path))
            return result;
        try
        {
            var root = XElement.Load(xml);
            var values = root.Name == "Configuration" ? root.Element(name) : null;
            if (values == null) return result;
            // LuaCs saves only edited fields. Preserve the other JSON settings.
            foreach (var property in typeof(Settings).GetProperties(BindingFlags.Instance | BindingFlags.Public))
            {
                string text = (string)values.Element(property.Name)?.Attribute("Value");
                if (text == null) continue;
                try
                {
                    if (property.PropertyType == typeof(float)) property.SetValue(result, ParseRate(text));
                    else if (property.PropertyType == typeof(bool)) property.SetValue(result, bool.Parse(text));
                    else if (property.PropertyType == typeof(int))
                    {
                        int cap = int.Parse(text, NumberStyles.Integer, CultureInfo.InvariantCulture);
                        if (cap < 0 || (property.Name == nameof(OutpostStockLimit) && (cap < 1 || cap > 10000))) throw new FormatException();
                        property.SetValue(result, cap);
                    }
                }
                catch (Exception ex) when (ex is FormatException or OverflowException)
                {
                    log("Ignored invalid saved menu value for " + property.Name + ".");
                }
            }
            result.Validate();
            log("Loaded saved Mod Gameplay Settings over local defaults or older JSON.");
        }
        catch (Exception ex) when (ex is XmlException or IOException or UnauthorizedAccessException)
        {
            log("Could not read saved menu settings. Using JSON or defaults.");
        }
        return result;
    }

    internal void Save(string path)
    {
        Validate();
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
            // Antivirus and cloud sync can briefly hold a newly closed settings file.
            for (int attempt = 0; ; attempt++)
            {
                try { File.Move(temp, path, true); break; }
                catch (Exception ex) when (attempt < 3 && ex is IOException or UnauthorizedAccessException)
                {
                    System.Threading.Thread.Sleep(10 << attempt);
                }
            }
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    internal string Summary()
    {
        string cap = !EnableSkillUncap ? "vanilla + talents" : MaximumSkillLevel == 0 ? "unlimited" : MaximumSkillLevel.ToString();
        return $"uncapping={EnableSkillUncap}, cap={cap}, diminishing returns={DiminishingReturns}\n" +
            string.Join(", ", Rates.Select(p => p.Name.Replace("Multiplier", "") + "=" +
                ((float)p.GetValue(this)).ToString("R", CultureInfo.InvariantCulture)));
    }
}
