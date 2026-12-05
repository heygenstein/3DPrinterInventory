using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace PrintInventory.Scanning.Security;

public record PairedDevice(string Id, string Name, string TokenHash, DateTime PairedAt);

// Pairing: the PC shows a 6-digit code, the phone sends it once and gets a long random token.
// Only a hash of the token is stored on disk.
public class PairingService
{
    private const int MaxWrongAttempts = 5;
    private static readonly TimeSpan CodeLifetime = TimeSpan.FromMinutes(10);

    private readonly object gate = new();
    private readonly string devicesFile;
    private readonly TimeProvider clock;
    private readonly List<PairedDevice> devices;

    private string code = "";
    private DateTimeOffset codeExpires;
    private int wrongAttempts;

    public PairingService(ServerOptions options, TimeProvider? clock = null)
    {
        this.clock = clock ?? TimeProvider.System;
        devicesFile = Path.Combine(options.DataFolder, "devices.json");
        devices = File.Exists(devicesFile)
            ? JsonSerializer.Deserialize<List<PairedDevice>>(File.ReadAllText(devicesFile)) ?? new()
            : new();
    }

    // The code to show on the PC. A new one is made when the old one expired or was used.
    public (string Code, DateTimeOffset Expires) CurrentCode()
    {
        lock (gate)
        {
            if (code == "" || clock.GetUtcNow() >= codeExpires)
            {
                NewCode();
            }
            return (code, codeExpires);
        }
    }

    // Returns the device token, or null when the code is wrong.
    public string? TryPair(string? enteredCode, string? deviceName)
    {
        lock (gate)
        {
            bool valid = code != "" && clock.GetUtcNow() < codeExpires && FixedEquals(enteredCode ?? "", code);
            if (!valid)
            {
                // After a few wrong guesses the code is thrown away.
                if (++wrongAttempts >= MaxWrongAttempts)
                {
                    code = "";
                    wrongAttempts = 0;
                }
                return null;
            }

            code = ""; // single use
            string token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            string name = string.IsNullOrWhiteSpace(deviceName) ? "Telefon" : deviceName.Trim();
            devices.Add(new PairedDevice(Guid.NewGuid().ToString("N"), name[..Math.Min(name.Length, 40)],
                Hash(token), DateTime.Now));
            Save();
            return token;
        }
    }

    public bool IsValidToken(string? token)
    {
        if (string.IsNullOrEmpty(token))
        {
            return false;
        }
        string hash = Hash(token);
        lock (gate)
        {
            return devices.Any(d => FixedEquals(d.TokenHash, hash));
        }
    }

    public IReadOnlyList<PairedDevice> Devices()
    {
        lock (gate)
        {
            return devices.ToList();
        }
    }

    public void Remove(string id)
    {
        lock (gate)
        {
            devices.RemoveAll(d => d.Id == id);
            Save();
        }
    }

    private void NewCode()
    {
        code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
        codeExpires = clock.GetUtcNow() + CodeLifetime;
        wrongAttempts = 0;
    }

    private void Save() => File.WriteAllText(devicesFile, JsonSerializer.Serialize(devices));

    private static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private static bool FixedEquals(string a, string b) =>
        CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));
}
