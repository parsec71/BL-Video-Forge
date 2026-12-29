using BLVideoForge.Core;
using BLVideoForge.Infrastructure;
using BLVideoForge.Localization;
using BLVideoForge.Services;
using BLVideoForge.UI;

namespace BLVideoForge;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        PortablePaths.Initialize();
        var logs=File.Exists(Path.Combine(PortablePaths.BaseDirectory,"logs.enabled"));
        if(logs) AppLogger.Initialize(PortablePaths.StartupLogPath);

        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, args) => HandleFatal(args.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception exception)
            {
                AppLogger.Fatal(exception, "Unhandled non-UI exception");
            }
        };

        try
        {
            AppLogger.Info($"=== START {AppMetadata.ProductName} {AppMetadata.Version} ===");
            AppLogger.Info($"Executable: {Application.ExecutablePath}");
            AppLogger.Info($"Base directory: {PortablePaths.BaseDirectory}");

            var settings = PortableSettings.Load();
            Localizer.SetLanguage(settings.Language);

            var processRunner = new ExternalProcessRunner();
            if(args.Contains("--tools") || !ToolSetup.Ready()) {
                Application.Run(new ToolSetup());
                if (!ToolSetup.Saved) return;
            }
            var tools = new ToolLocator().Locate();
            var capabilities = new FfmpegCapabilityService(processRunner)
                .InspectAsync(tools, CancellationToken.None)
                .GetAwaiter()
                .GetResult();

            AppLogger.Info("ffmpeg: " + tools.FfmpegPath);
            AppLogger.Info("ffprobe: " + tools.FfprobePath);
            AppLogger.Info("mpv: " + tools.MpvPath);
            AppLogger.Info($"FFmpeg capabilities: {capabilities.Demuxers.Count} demuxers, " +
                           $"{capabilities.Decoders.Count} decoders, {capabilities.Encoders.Count} encoders");

            if(logs) try
            {
                Directory.CreateDirectory(PortablePaths.MainLogDirectory);
                var sessionLogPath = Path.Combine(
                    PortablePaths.MainLogDirectory,
                    $"BLVideoForge_{DateTime.Now:yyyy-MM-dd_HH-mm-ss}.log");
                AppLogger.Initialize(sessionLogPath);
                AppLogger.Info($"=== SESSION {AppMetadata.ProductName} {AppMetadata.Version} ===");
                AppLogger.Info("Startup diagnostics: " + PortablePaths.StartupLogPath);
            }
            catch (Exception exception)
            {
                AppLogger.Warning(exception, "Could not initialize the session log directory");
            }

            using var form = new MainForm(settings);
            using var controller = new ApplicationController(
                form,
                settings,
                tools,
                capabilities,
                processRunner);
            controller.Initialize();
            if(args.Length==1 && args[0]!="--tools") form.Shown+=(_,_)=>form.BeginInvoke(new Action(()=>form.OpenFromShell(args[0])));
            Application.Run(form);
        }
        catch (Exception exception)
        {
            HandleFatal(exception);
        }
        finally
        {
            AppLogger.Dispose();
        }
    }

    private static void HandleFatal(Exception exception)
    {
        AppLogger.Fatal(exception, "Fatal application error");

        try
        {
            var error = new Form { Text=AppMetadata.ProductName, Width=600, Height=210 };
            error.Controls.Add(new TextBox { Multiline=true, ReadOnly=true, Dock=DockStyle.Fill,
                Text=exception.Message+Environment.NewLine+"BLVideoForge.exe --tools" });
            if(Application.MessageLoop) error.Show(); else Application.Run(error);
        }
        catch
        {
            // There is no safe UI fallback left. The portable startup log contains the details.
        }
    }
}
