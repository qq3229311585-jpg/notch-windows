using System.Runtime.InteropServices;
using System.Text;

namespace Notch.Platform;

/// Mac 的钥匙串。服务名就是在「钥匙串访问」里看到的名字。
public sealed partial class MacSecrets(string service = "Notch") : ISecrets
{
    private const string Security = "/System/Library/Frameworks/Security.framework/Security";
    private const string Foundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    private const int NotFound = -25300;

    [LibraryImport(Security, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int SecKeychainFindGenericPassword(nint keychain, uint serviceLength, string service,
        uint nameLength, string name, out uint length, out nint data, out nint item);
    [LibraryImport(Security, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int SecKeychainAddGenericPassword(nint keychain, uint serviceLength, string service,
        uint nameLength, string name, uint length, byte[] data, nint item);
    [LibraryImport(Security)] private static partial int SecKeychainItemModifyAttributesAndData(nint item, nint attributes, uint length, byte[] data);
    [LibraryImport(Security)] private static partial int SecKeychainItemDelete(nint item);
    [LibraryImport(Security)] private static partial int SecKeychainItemFreeContent(nint attributes, nint data);
    [LibraryImport(Foundation)] private static partial void CFRelease(nint o);

    public string? Read(string name)
    {
        if (Find(name, out var length, out var data, out var item) != 0) return null;
        var value = Marshal.PtrToStringUTF8(data, (int)length);
        _ = SecKeychainItemFreeContent(0, data);
        CFRelease(item);
        return value;
    }

    public void Write(string name, string? value)
    {
        var bytes = value is null ? [] : Encoding.UTF8.GetBytes(value);
        var status = Find(name, out _, out var data, out var item);
        if (status == 0)
        {
            _ = SecKeychainItemFreeContent(0, data);
            status = value is null ? SecKeychainItemDelete(item)
                : SecKeychainItemModifyAttributesAndData(item, 0, (uint)bytes.Length, bytes);
            CFRelease(item);
        }
        else if (status == NotFound)
            status = value is null ? 0 : SecKeychainAddGenericPassword(0, Length(service), service, Length(name), name, (uint)bytes.Length, bytes, 0);
        if (status != 0) throw new IOException($"钥匙串出错 {status}");
    }

    private int Find(string name, out uint length, out nint data, out nint item) =>
        SecKeychainFindGenericPassword(0, Length(service), service, Length(name), name, out length, out data, out item);

    private static uint Length(string text) => (uint)Encoding.UTF8.GetByteCount(text);
}
