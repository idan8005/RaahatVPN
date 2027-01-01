using System.Text;
using System.Text.RegularExpressions;
using RaahatVPN.Application.Abstractions;
namespace RaahatVPN.Infrastructure.Logging;
public sealed class RotatingFileLogger:IAppLogger
{
    private const long MaxBytes=2*1024*1024;
    private static readonly Regex Profiles=new(@"(?i)\b(?:vless|vmess|trojan|ss|shadowsocks)://\S+",RegexOptions.Compiled);
    private static readonly Regex Secrets=new(@"(?i)\b(password|passwd|token|access[_-]?token|api[_-]?key|secret|uuid)\s*[:=]\s*[^;\s,]+",RegexOptions.Compiled);
    private readonly object _sync=new();
    public RotatingFileLogger(IAppPaths paths)=>LogPath=Path.Combine(paths.LogsDirectory,"app.log");
    public string LogPath{get;}
    public void Write(string message,Exception? exception=null)
    {
        try
        {
            var text=$"[{DateTimeOffset.Now:O}] {Redact(message)}{Environment.NewLine}";
            if(exception is not null)text+=Redact(exception.ToString())+Environment.NewLine;
            var bytes=Encoding.UTF8.GetBytes(text);
            lock(_sync)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
                if(File.Exists(LogPath)&&new FileInfo(LogPath).Length+bytes.Length>MaxBytes)Rotate();
                using var stream=new FileStream(LogPath,FileMode.Append,FileAccess.Write,FileShare.Read);stream.Write(bytes);
            }
        }catch{}
    }
    private void Rotate()
    {
        for(var i=3;i>=1;i--)
        {
            var source=i==1?LogPath:$"{LogPath}.{i-1}";var target=$"{LogPath}.{i}";if(!File.Exists(source))continue;
            try{if(File.Exists(target))File.Delete(target);File.Move(source,target);}catch(IOException){if(i==1)return;}
        }
    }
    private static string Redact(string value)=>Secrets.Replace(Profiles.Replace(value,"[PROFILE-REDACTED]"),"$1=[REDACTED]");
}