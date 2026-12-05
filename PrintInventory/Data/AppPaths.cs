namespace PrintInventory.Data;

// All file locations used by the app, in one place.
// Everything lives under %LocalAppData%\PrintInventory.
public static class AppPaths
{
    public static string DataFolder
    {
        get
        {
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string folder = Path.Combine(localAppData, "PrintInventory");
            Directory.CreateDirectory(folder); // Does nothing if the folder already exists.
            return folder;
        }
    }

    public static string DatabaseFile => Path.Combine(DataFolder, "printinventory.db");

    public static string ImagesFolder => CreateSubfolder("Images");

    // Model files (.stl) that came from the phone or were added with "Envantere ekle".
    public static string ModelsFolder => CreateSubfolder("Models");

    // Everything of the phone connection: scans, certificate, paired devices.
    public static string PhoneFolder => CreateSubfolder("Phone");

    public static string SettingsFile => Path.Combine(DataFolder, "settings.json");

    private static string CreateSubfolder(string name)
    {
        string folder = Path.Combine(DataFolder, name);
        Directory.CreateDirectory(folder); // Does nothing if the folder already exists.
        return folder;
    }
}
