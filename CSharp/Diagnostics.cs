using System;
using System.IO;
using System.Text;

namespace SkillsUnbound;

internal static class Diagnostics
{
    internal const int Limit = 256 * 1024;
    internal static string DirectoryPath;
    internal static bool Enabled { get; private set; }
    private static long sampleAfter;
    private static readonly object gate = new();

    internal static void Enable(bool enabled)
    {
        Enabled = enabled;
        if (enabled) Write("Started Skills Unbound " + Plugin.Version);
    }

    internal static void Gain(Barotrauma.Identifier id, float before, float delta, float after)
    {
        if (!Enabled || Environment.TickCount64 < sampleAfter) return;
        sampleAfter = Environment.TickCount64 + 1000;
        Write($"Gain {id} level={before:R} delta={delta:R} result={after:R}");
    }

    internal static void Write(string message)
    {
        if (!Enabled) return;
        lock (gate)
        {
            try
            {
                string path = Path.Combine(DirectoryPath, "skills.log");
                Directory.CreateDirectory(DirectoryPath);
                string line = $"{DateTime.UtcNow:O} {message[..Math.Min(message.Length, 512)]}\n";
                if (File.Exists(path) && new FileInfo(path).Length + Encoding.UTF8.GetByteCount(line) > Limit)
                    File.Move(path, path + ".1", true);
                File.AppendAllText(path, line);
            }
            catch (Exception)
            {
                // A read-only folder must never prevent skill gain.
                Enabled = false;
            }
        }
    }
}
