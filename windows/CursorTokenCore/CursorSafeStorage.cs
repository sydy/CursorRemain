using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace CursorTokenCore;

/// <summary>
/// Reads and writes Cursor's Electron safeStorage values
/// (<c>cursor-safe-storage:v1:base64(v10 + nonce + ciphertext + tag)</c>).
/// The AES key lives in Cursor's <c>Local State</c> under <c>os_crypt.encrypted_key</c>,
/// wrapped with Windows DPAPI for the current user.
/// </summary>
public static class CursorSafeStorage
{
    public const string ValuePrefix = "cursor-safe-storage:v1:";
    const string ChromiumV10 = "v10";
    const int NonceBytes = 12;
    const int TagBytes = 16;
    const int KeyBytes = 32;

    public static bool IsEncrypted(string? value) =>
        !string.IsNullOrEmpty(value) && value.StartsWith(ValuePrefix, StringComparison.Ordinal);

    public static bool TryPlaintext(string? stored, string? stateDbPath, out string plaintext)
    {
        plaintext = stored ?? "";
        if (!IsEncrypted(stored)) return true;
        if (!TryLoadKey(LocalStatePathFor(stateDbPath), out var key)) return false;
        return TryDecryptWithKey(key, stored!, out plaintext);
    }

    /// <summary>Returns the original value when it is already plaintext or cannot be encrypted.</summary>
    public static string ProtectIfPossible(string plaintext, string? stateDbPath)
    {
        if (string.IsNullOrEmpty(plaintext) || IsEncrypted(plaintext)) return plaintext;
        if (!TryLoadKey(LocalStatePathFor(stateDbPath), out var key)) return plaintext;
        return TryEncryptWithKey(key, plaintext, out var stored) ? stored : plaintext;
    }

    public static string? LocalStatePathFor(string? stateDbPath)
    {
        if (!string.IsNullOrWhiteSpace(stateDbPath))
        {
            try
            {
                var dir = Path.GetDirectoryName(Path.GetFullPath(stateDbPath));
                // <root>/User/globalStorage/state.vscdb -> <root>/Local State
                for (var i = 0; i < 2 && !string.IsNullOrEmpty(dir); i++)
                    dir = Path.GetDirectoryName(dir);
                if (!string.IsNullOrEmpty(dir))
                {
                    var candidate = Path.Combine(dir, "Local State");
                    if (File.Exists(candidate)) return candidate;
                }
            }
            catch { }
            return null;
        }
        var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        foreach (var folder in new[] { "Cursor", "Cursor Nightly", "Cursor - Insiders" })
        {
            var candidate = Path.Combine(roaming, folder, "Local State");
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }

    static bool TryLoadKey(string? localStatePath, out byte[] key)
    {
        key = [];
        if (string.IsNullOrWhiteSpace(localStatePath) || !File.Exists(localStatePath)) return false;
        if (!OperatingSystem.IsWindows()) return false;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(localStatePath));
            if (!doc.RootElement.TryGetProperty("os_crypt", out var crypt)
                || crypt.ValueKind != JsonValueKind.Object
                || !crypt.TryGetProperty("encrypted_key", out var enc)
                || enc.ValueKind != JsonValueKind.String)
                return false;
            var wrapped = Convert.FromBase64String(enc.GetString() ?? "");
            if (wrapped.Length <= 5 || Encoding.UTF8.GetString(wrapped, 0, 5) != "DPAPI") return false;
            var plain = ProtectedData.Unprotect(wrapped[5..], null, DataProtectionScope.CurrentUser);
            if (plain.Length != KeyBytes) return false;
            key = plain;
            return true;
        }
        catch { return false; }
    }

    internal static bool TryDecryptWithKey(byte[] key, string stored, out string plaintext)
    {
        plaintext = "";
        if (key.Length != KeyBytes || !IsEncrypted(stored)) return false;
        try
        {
            var payload = Convert.FromBase64String(stored[ValuePrefix.Length..]);
            if (payload.Length < ChromiumV10.Length + NonceBytes + TagBytes) return false;
            if (Encoding.ASCII.GetString(payload, 0, ChromiumV10.Length) != ChromiumV10) return false;
            var nonce = payload.AsSpan(ChromiumV10.Length, NonceBytes);
            var cipher = payload.AsSpan(ChromiumV10.Length + NonceBytes, payload.Length - ChromiumV10.Length - NonceBytes - TagBytes);
            var tag = payload.AsSpan(payload.Length - TagBytes, TagBytes);
            var output = new byte[cipher.Length];
            using var aes = new AesGcm(key, TagBytes);
            aes.Decrypt(nonce, cipher, tag, output);
            plaintext = Encoding.UTF8.GetString(output);
            return true;
        }
        catch
        {
            plaintext = "";
            return false;
        }
    }

    internal static bool TryEncryptWithKey(byte[] key, string plaintext, out string stored)
    {
        stored = "";
        if (key.Length != KeyBytes) return false;
        try
        {
            var plain = Encoding.UTF8.GetBytes(plaintext);
            var nonce = RandomNumberGenerator.GetBytes(NonceBytes);
            var cipher = new byte[plain.Length];
            var tag = new byte[TagBytes];
            using (var aes = new AesGcm(key, TagBytes))
                aes.Encrypt(nonce, plain, cipher, tag);
            var payload = new byte[ChromiumV10.Length + NonceBytes + cipher.Length + TagBytes];
            Encoding.ASCII.GetBytes(ChromiumV10, payload.AsSpan(0, ChromiumV10.Length));
            nonce.CopyTo(payload.AsSpan(ChromiumV10.Length, NonceBytes));
            cipher.CopyTo(payload.AsSpan(ChromiumV10.Length + NonceBytes, cipher.Length));
            tag.CopyTo(payload.AsSpan(payload.Length - TagBytes, TagBytes));
            stored = ValuePrefix + Convert.ToBase64String(payload);
            return true;
        }
        catch
        {
            stored = "";
            return false;
        }
    }
}