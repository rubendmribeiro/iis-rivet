using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace IISRivet;

internal sealed record RemoteIisProfile(Guid Id, Uri Endpoint, string Account, byte[] Password, RemoteIisInventory Inventory)
{
    internal static RemoteIisProfile Create(Uri endpoint, string account, SecureString password, RemoteIisInventory inventory)
    {
        var plain = new byte[checked(password.Length * 2)];
        var pointer = Marshal.SecureStringToGlobalAllocUnicode(password);
        try
        {
            Marshal.Copy(pointer, plain, 0, plain.Length);
            var protectedPassword = ProtectedData.Protect(plain, Purpose(endpoint, account), DataProtectionScope.CurrentUser);
            return new(Guid.NewGuid(), endpoint, account, protectedPassword, inventory with { Recycle = null });
        }
        finally
        {
            Marshal.ZeroFreeGlobalAllocUnicode(pointer);
            CryptographicOperations.ZeroMemory(plain);
        }
    }

    internal SecureString OpenPassword()
    {
        var plain = ProtectedData.Unprotect(Password, Purpose(Endpoint, Account), DataProtectionScope.CurrentUser);
        var secret = new SecureString();
        try
        {
            for (var index = 0; index + 1 < plain.Length; index += 2)
                secret.AppendChar((char)(plain[index] | plain[index + 1] << 8));
            secret.MakeReadOnly();
            return secret;
        }
        catch { secret.Dispose(); throw; }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }

    private static byte[] Purpose(Uri endpoint, string account) => Encoding.UTF8.GetBytes($"IIS Rivet remote\n{endpoint.AbsoluteUri}\n{account}");
}

internal sealed class RemoteIisProfileStore(string? storagePath = null)
{
    private readonly string path = storagePath ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "IIS Rivet", "remote.json");

    internal RemoteIisProfile? Load()
    {
        try
        {
            var saved = JsonSerializer.Deserialize<RemoteIisProfile>(File.ReadAllText(path));
            if (saved is not { Endpoint.IsAbsoluteUri: true, Inventory: { Iis: true, Sites: not null, Pools: not null }, Password.Length: > 0 }
                || string.IsNullOrWhiteSpace(saved.Account) || saved.Account.Any(char.IsControl)
                || saved.Endpoint != RemoteIis.Endpoint(saved.Endpoint.Host, saved.Endpoint.Scheme == "https"))
                throw new InvalidDataException(Lang.T("A ligação guardada do IIS remoto é inválida."));
            return saved;
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }

    internal bool Save(RemoteIisProfile profile, bool onlyIfCurrent = false) => UpdateFile(() =>
    {
        if (onlyIfCurrent && Load()?.Id != profile.Id) return false;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var pending = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(pending, JsonSerializer.Serialize(profile));
            File.Move(pending, path, overwrite: true);
            return true;
        }
        finally { File.Delete(pending); }
    });

    internal bool Remove(Guid id) => UpdateFile(() =>
    {
        if (Load()?.Id != id) return false;
        File.Delete(path);
        return true;
    });

    private bool UpdateFile(Func<bool> action)
    {
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(path).ToUpperInvariant())));
        using var mutex = new Mutex(false, $"IISRivet-Remote-{key}");
        try
        {
            if (!mutex.WaitOne(TimeSpan.FromSeconds(2)))
                throw new IOException(Lang.T("A ligação do IIS remoto está a ser atualizada por outra instância."));
        }
        catch (AbandonedMutexException) { }
        try { return action(); }
        finally { mutex.ReleaseMutex(); }
    }
}
