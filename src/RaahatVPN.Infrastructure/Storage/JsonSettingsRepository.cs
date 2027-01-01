using System.Text.Json;
using RaahatVPN.Application.Abstractions;
using RaahatVPN.Services;
namespace RaahatVPN.Infrastructure.Storage;
public sealed class JsonSettingsRepository:ISettingsRepository
{
    private const int CurrentSchema=2;
    private static readonly JsonSerializerOptions Options=new(){PropertyNameCaseInsensitive=true,WriteIndented=true};
    private readonly IAppPaths _paths;private readonly IAppLogger _logger;
    public JsonSettingsRepository(IAppPaths paths,IAppLogger logger){_paths=paths;_logger=logger;}
    public async Task<AppSettings> LoadAsync(CancellationToken cancellationToken=default)
    {
        var path=_paths.SettingsFilePath;if(!File.Exists(path))return new AppSettings();
        try
        {
            await using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,32768,FileOptions.Asynchronous|FileOptions.SequentialScan);
            var settings=await JsonSerializer.DeserializeAsync<AppSettings>(stream,Options,cancellationToken).ConfigureAwait(false)??new AppSettings();
            if(settings.SchemaVersion<1){settings.Theme="system";settings.EcoMode=false;}
            settings.SchemaVersion=CurrentSchema;Normalize(settings);return settings;
        }
        catch(OperationCanceledException)when(cancellationToken.IsCancellationRequested){throw;}
        catch(Exception ex)when(ex is IOException or JsonException or UnauthorizedAccessException){_logger.Write("Settings load failed; safe defaults selected.",ex);return new AppSettings();}
    }
    public async Task SaveAsync(AppSettings settings,CancellationToken cancellationToken=default)
    {
        ArgumentNullException.ThrowIfNull(settings);Normalize(settings);settings.SchemaVersion=CurrentSchema;
        var target=_paths.SettingsFilePath;var temp=_paths.GetSafePath($"settings.{Guid.NewGuid():N}.tmp");var backup=_paths.GetSafePath("settings.previous.json");
        var bytes=JsonSerializer.SerializeToUtf8Bytes(settings,Options);
        try
        {
            await using(var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None,32768,FileOptions.Asynchronous|FileOptions.WriteThrough))
            {await stream.WriteAsync(bytes,cancellationToken).ConfigureAwait(false);await stream.FlushAsync(cancellationToken).ConfigureAwait(false);stream.Flush(true);}
            if(File.Exists(target))try{File.Copy(target,backup,true);}catch(IOException ex){_logger.Write("Settings backup could not be refreshed.",ex);}
            File.Move(temp,target,true);
        }
        finally{try{if(File.Exists(temp))File.Delete(temp);}catch(IOException ex){_logger.Write("Temporary settings cleanup failed.",ex);}}
    }
    private static void Normalize(AppSettings s)
    {
        s.GitHubRepository=string.IsNullOrWhiteSpace(s.GitHubRepository)?"idan8005/RaahatVPN":s.GitHubRepository.Trim();
        s.Language=s.Language.Equals("en",StringComparison.OrdinalIgnoreCase)?"en":"fa";
        var theme=s.Theme.Trim().ToLowerInvariant();s.Theme=theme is "light" or "dark" or "system"?theme:"system";
    }
}