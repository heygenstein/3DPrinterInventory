using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace PrintInventory.Services;

// Writes a .curaprofile file that Creality Slicer 4.8.2 can import
// (Preferences → Profiles → Import).
//
// The file is a zip with two text entries: one for the printer ("global") settings
// and one for the extruder settings.
public class CuraProfileExporter
{
    public void Export(string filePath, string profileName, IReadOnlyList<SlicerSetting> settings)
    {
        using var stream = new FileStream(filePath, FileMode.Create);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Create);

        WriteEntry(archive, "envanter_global", BuildContainer(profileName, settings.Where(s => s.IsGlobal), position: null));
        WriteEntry(archive, "envanter_extruder_0", BuildContainer(profileName, settings.Where(s => !s.IsGlobal), position: 0));
    }

    private static string BuildContainer(string profileName, IEnumerable<SlicerSetting> settings, int? position)
    {
        var text = new StringBuilder();
        text.Append("[general]\n");
        text.Append("version = 4\n");
        text.Append($"name = {profileName}\n");
        text.Append("definition = creality_base\n\n");
        text.Append("[metadata]\n");
        text.Append("type = quality_changes\n");
        text.Append("quality_type = standard\n");
        text.Append("setting_version = 16\n");
        if (position != null)
        {
            text.Append($"position = {position}\n");
        }
        text.Append("\n[values]\n");
        foreach (SlicerSetting setting in settings)
        {
            text.Append($"{setting.Key} = {FormatValue(setting.Value)}\n");
        }
        return text.ToString();
    }

    // The app runs with Turkish culture, but the slicer needs "0.12", not "0,12".
    private static string FormatValue(object value)
    {
        if (value is bool flag)
        {
            return flag ? "True" : "False";
        }
        return Convert.ToString(value, CultureInfo.InvariantCulture)!;
    }

    private static void WriteEntry(ZipArchive archive, string name, string content)
    {
        ZipArchiveEntry entry = archive.CreateEntry(name);
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
        writer.Write(content);
    }
}
