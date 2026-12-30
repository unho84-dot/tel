using System.IO;
using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Win32;
using TelegramBatchManager.Core;
using TelegramBatchManager.Infrastructure;
using TelegramBatchManager.Scheduler;
using TelegramBatchManager.Telegram;

namespace TelegramBatchManager.App;

public partial class App : Application
{
    private IHost? _host;
    private static Mutex? _mutex;
    private IScheduleRepository? _scheduleStore;
    private MainViewModel? _mainViewModel;
    private readonly SemaphoreSlim _powerModeGate = new(1, 1);
    private bool _resumeGlobalAfterPower;

    private async void Application_Startup(object sender, StartupEventArgs e)
    {
        var stage = "단일 실행 확인";
        var root = Environment.GetEnvironmentVariable("TBM2_DATA_ROOT");
        try
        {
            _mutex = new Mutex(true, "TelegramBatchManagerV2.SingleInstance", out var createdNew);
            if (!createdNew) { MessageBox.Show("Telegram Batch Manager V2가 이미 실행 중입니다.", "중복 실행", MessageBoxButton.OK, MessageBoxImage.Information); Shutdown(); return; }
            var configuredRoot = root;
            root = string.IsNullOrWhiteSpace(configuredRoot)
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TelegramBatchManagerV2")
                : Path.GetFullPath(configuredRoot);
            var databasePath = Path.Combine(root, "data", "manager.db");
            stage = "SQLite 연결 및 스키마 확인";
            var store = new SqliteScheduleRepository(databasePath);
            _scheduleStore = store;
            var workspace = new SqliteWorkspaceRepository(databasePath);
            await store.InitializeAsync();
            stage = "예약 복구";
            var recovery = await store.PrepareStartupAsync(TimeProvider.System.GetUtcNow());
            stage = "서비스 구성";
            _host = Host.CreateDefaultBuilder().ConfigureServices(services =>
            {
                services.AddSingleton<IScheduleRepository>(store);
                services.AddSingleton<IWorkspaceRepository>(workspace);
                services.AddSingleton<IMessageTemplateRepository>(workspace);
                services.AddSingleton<ITelegramService>(_ => new MockTelegramService(10));
                services.AddSingleton<IUserConfirmation, WpfUserConfirmation>();
                services.AddSingleton(TimeProvider.System);
                services.AddHostedService<ScheduleWorker>();
                services.AddHostedService<PersistentSendWorker>();
                services.AddSingleton<MainViewModel>();
                services.AddSingleton<MainWindow>();
            }).Build();
            stage = "작업공간 불러오기";
            var viewModel = _host.Services.GetRequiredService<MainViewModel>();
            _mainViewModel = viewModel;
            await viewModel.InitializeAsync();
            if (e.Args.Length >= 3 && string.Equals(e.Args[0], "--capture-ui", StringComparison.OrdinalIgnoreCase))
                viewModel.NavigateCommand.Execute(e.Args[2]);
            viewModel.Activity.Insert(0, $"{DateTime.Now:HH:mm:ss}  재실행 복구 · 시간경과 {recovery.ElapsedSchedules}건 / 중단 작업 {recovery.InterruptedSchedules}건 / 미래 예약 유지 {recovery.FutureSchedules}건");
            stage = "전송 서비스 시작";
            await _host.StartAsync();
            stage = "메인 화면 생성";
            var window = _host.Services.GetRequiredService<MainWindow>();
            window.DataContext = viewModel;
            if (e.Args.Length >= 2 && string.Equals(e.Args[0], "--capture-ui", StringComparison.OrdinalIgnoreCase))
            {
                var capturePath = e.Args[1];
                window.Loaded += async (_, _) =>
                {
                    await window.Dispatcher.InvokeAsync(() => window.UpdateLayout(), System.Windows.Threading.DispatcherPriority.Render);
                    window.CaptureRenderedView(capturePath);
                    Shutdown();
                };
            }
            MainWindow = window; window.Show();
            SystemEvents.PowerModeChanged += OnPowerModeChanged;
        }
        catch (Exception ex)
        {
            var diagnostic = WriteStartupDiagnostic(root, stage, ex);
            MessageBox.Show($"시작 중 오류가 발생했습니다. 단계: {stage}\n오류 형식: {ex.GetType().Name}\n진단 파일: {diagnostic}\n기존 데이터는 변경하지 않았습니다.", "프로그램 시작 오류", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(-1);
        }
    }

    private static string WriteStartupDiagnostic(string? dataRoot, string stage, Exception exception)
    {
        var roots = new[]
        {
            string.IsNullOrWhiteSpace(dataRoot) ? null : Path.Combine(dataRoot, "diagnostics"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TelegramBatchManagerV2", "diagnostics"),
            Path.Combine(Path.GetTempPath(), "TelegramBatchManagerV2-diagnostics")
        };
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        foreach (var directory in roots.Where(x => !string.IsNullOrWhiteSpace(x)).Distinct())
        {
            try
            {
                Directory.CreateDirectory(directory!);
                var path = Path.Combine(directory!, "startup-error.txt");
                var lines = new List<string> { $"{DateTimeOffset.Now:O} stage={stage}" };
                for (var current = exception; current is not null; current = current.InnerException!)
                {
                    var sqliteCode = current.GetType().GetProperty("SqliteErrorCode")?.GetValue(current);
                    lines.Add($"type={current.GetType().FullName}; hresult=0x{current.HResult:X8}; sqlite={sqliteCode ?? "n/a"}");
                    lines.Add("message=" + (current.Message ?? "").Replace(profile, "[USER_PROFILE]", StringComparison.OrdinalIgnoreCase));
                    if (!string.IsNullOrWhiteSpace(current.StackTrace)) lines.Add("stack=" + current.StackTrace.Replace(profile, "[USER_PROFILE]", StringComparison.OrdinalIgnoreCase));
                }
                File.AppendAllLines(path, lines);
                return path;
            }
            catch { }
        }
        return "진단 파일을 저장하지 못했습니다.";
    }

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        _ = HandlePowerModeAsync(e.Mode);
    }

    private async Task HandlePowerModeAsync(PowerModes mode)
    {
        if (_scheduleStore is null) return;
        await _powerModeGate.WaitAsync();
        try
        {
            if (mode == PowerModes.Suspend)
            {
                _resumeGlobalAfterPower = !await _scheduleStore.IsGlobalPausedAsync();
                if (_resumeGlobalAfterPower)
                {
                    await _scheduleStore.SetGlobalPausedAsync(true);
                    if (_mainViewModel is not null) _mainViewModel.GlobalPaused = true;
                }
                return;
            }
            if (mode != PowerModes.Resume) return;
            var count = await _scheduleStore.ExpireDuePendingAsync(TimeProvider.System.GetUtcNow());
            if (count > 0 && _mainViewModel is not null)
            {
                _mainViewModel.Activity.Insert(0, $"{DateTime.Now:HH:mm:ss}  절전 복귀 복구 · 시간경과 예약 {count}건을 자동 발송하지 않았습니다.");
                await _mainViewModel.RefreshSchedulesCommand.ExecuteAsync(null);
            }
            if (_resumeGlobalAfterPower)
            {
                await _scheduleStore.SetGlobalPausedAsync(false);
                if (_mainViewModel is not null) _mainViewModel.GlobalPaused = false;
            }
            _resumeGlobalAfterPower = false;
        }
        catch (Exception ex)
        {
            if (_mainViewModel is not null) _mainViewModel.StatusText = $"DEMO MODE · 절전 복귀 예약 복구 오류 ({ex.GetType().Name})";
        }
        finally { _powerModeGate.Release(); }
    }

    private async void Application_Exit(object sender, ExitEventArgs e)
    {
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        if (_host is not null) { using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2)); await _host.StopAsync(timeout.Token); _host.Dispose(); }
        _mutex?.ReleaseMutex(); _mutex?.Dispose();
    }
}
