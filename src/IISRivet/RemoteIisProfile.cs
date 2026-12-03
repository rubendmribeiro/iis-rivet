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
            return new(Guid.NewGuid(), endpoint, account, protectedPassword, inventory with { Recycle = null, OperationError = null });
        }
        finally
        {
            Marshal.ZeroFreeGlobalAllocUnicode(pointer);
            CryptographicOperations.ZeroMemory(plain);
        }
    }

    internal SecureString OpenPassword(RemoteIisProfileStore? store = null)
    {
        if (store is not null && store.Load()?.Id != Id)
            throw new InvalidOperationException(Lang.T("A ligação guardada foi alterada noutra instância."));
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
            if (saved is not { Endpoint.IsAbsoluteUri: true, Inventory: { Iis: true }, Password.Length: > 0 }
                || saved.Id == Guid.Empty || !ValidInventory(saved.Inventory.Sites) || !ValidInventory(saved.Inventory.Pools)
                || string.IsNullOrWhiteSpace(saved.Account) || saved.Account.Any(char.IsControl)
                || !string.Equals(saved.Endpoint.AbsoluteUri,
                    RemoteIis.Endpoint(saved.Endpoint.Host, saved.Endpoint.Scheme == "https").AbsoluteUri, StringComparison.Ordinal))
                throw InvalidProfile();
            return saved;
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
        catch (Exception error) when (error is JsonException or InvalidOperationException) { throw InvalidProfile(); }
    }

    private static bool ValidInventory(RemoteIisItem[]? items) => items is not null &&
        items.All(item => item is not null && !string.IsNullOrWhiteSpace(item.Name));

    private static InvalidDataException InvalidProfile() => new(Lang.T("A ligação guardada do IIS remoto é inválida."));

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
