namespace PrintInventory.Scanning;

// Settings of the phone server.
public class ServerOptions
{
    public string DataFolder { get; init; } = "";
    public int HttpPort { get; init; } = 7080;
    public int HttpsPort { get; init; } = 7443;
    public string ToolsFolder { get; init; } = FindToolsFolder();
    public string WebRootFolder { get; init; } = Path.Combine(AppContext.BaseDirectory, "ScanWeb");

    public string PythonPath => Path.Combine(ToolsFolder, "meshproc", ".venv", "Scripts", "python.exe");
    public string CertificateFolder => Path.Combine(DataFolder, "certs");
    public string CertificateFile => Path.Combine(CertificateFolder, "cert.pem");
    public string KeyFile => Path.Combine(CertificateFolder, "key.pem");
    public string RootCertificateFile => Path.Combine(CertificateFolder, "rootCA.crt");

    // The "tools" folder is in the repository root; search upwards from the program folder.
    private static string FindToolsFolder()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder != null; folder = folder.Parent)
        {
            string candidate = Path.Combine(folder.FullName, "tools");
            if (Directory.Exists(Path.Combine(candidate, "meshproc")))
            {
                return candidate;
            }
        }
        return Path.Combine(AppContext.BaseDirectory, "tools");
    }
}
