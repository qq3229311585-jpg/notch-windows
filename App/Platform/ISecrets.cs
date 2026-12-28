namespace Notch.Platform;

/// 密码和密钥存在系统自己的保险柜里，不进设置文件、日志、命令行。名字：qianwen、icloud。
public interface ISecrets
{
    string? Read(string name);
    /// value 是 null 就删掉。
    void Write(string name, string? value);
}
