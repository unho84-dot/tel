using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using TelegramBatchManager.Core;

namespace TelegramBatchManager.App;

public partial class MainWindow : Window
{
    private readonly DispatcherTimer _refreshTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private bool _closeAccepted;

    public MainWindow()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => ApplyPage();
        Loaded += (_, _) =>
        {
            if (DataContext is MainViewModel vm) vm.PropertyChanged += (_, args) => { if (args.PropertyName == nameof(vm.CurrentPage)) Dispatcher.Invoke(ApplyPage); };
            _refreshTimer.Tick += (_, _) => { if (DataContext is MainViewModel vm) { vm.ClockText = DateTime.Now.ToString("HH:mm:ss"); vm.RefreshSchedulesCommand.Execute(null); } };
            _refreshTimer.Start();
        };
        Closing += OnClosing;
        Closed += (_, _) => _refreshTimer.Stop();
    }

    public void CaptureRenderedView(string filePath)
    {
        UpdateLayout();
        var dpi = VisualTreeHelper.GetDpi(RootLayout);
        var width = Math.Max(1, (int)Math.Ceiling(RootLayout.ActualWidth * dpi.DpiScaleX));
        var height = Math.Max(1, (int)Math.Ceiling(RootLayout.ActualHeight * dpi.DpiScaleY));
        var bitmap = new RenderTargetBitmap(width, height, dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        var visual = new DrawingVisual();
        using (var drawing = visual.RenderOpen())
            drawing.DrawRectangle(new VisualBrush(RootLayout) { Stretch = Stretch.Fill }, null, new Rect(0, 0, RootLayout.ActualWidth, RootLayout.ActualHeight));
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(filePath))!);
        using var output = File.Create(filePath);
        encoder.Save(output);
    }

    private void ApplyPage()
    {
        var page = (DataContext as MainViewModel)?.CurrentPage;
        SendPage.Visibility = page == "일괄 발송" ? Visibility.Visible : Visibility.Collapsed;
        SchedulePage.Visibility = page == "예약 관리" ? Visibility.Visible : Visibility.Collapsed;
        ChatPage.Visibility = page == "대화방 관리" ? Visibility.Visible : Visibility.Collapsed;
        GroupPage.Visibility = page == "그룹 관리" ? Visibility.Visible : Visibility.Collapsed;
        TemplatePage.Visibility = page == "메시지 템플릿" ? Visibility.Visible : Visibility.Collapsed;
        HistoryPage.Visibility = page == "작업 이력" ? Visibility.Visible : Visibility.Collapsed;
        SettingsPage.Visibility = page == "환경설정" ? Visibility.Visible : Visibility.Collapsed;
        PlaceholderPage.Visibility = page is "일괄 발송" or "예약 관리" or "대화방 관리" or "그룹 관리" or "메시지 템플릿" or "작업 이력" or "환경설정" ? Visibility.Collapsed : Visibility.Visible;
    }

    private async void MessageGrid_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.V || (Keyboard.Modifiers & ModifierKeys.Control) == 0 || sender is not DataGrid grid || DataContext is not MainViewModel vm) return;
        e.Handled = true;
        if (grid.CurrentCell.Item is not MessageRowViewModel row) { MessageBox.Show("붙여넣기를 시작할 메시지 행을 선택하세요.", "엑셀 붙여넣기"); return; }
        try
        {
            var result = await vm.PasteAsync(row, Clipboard.GetText());
            if (result.Error is not null) MessageBox.Show(result.Error, "엑셀 붙여넣기", MessageBoxButton.OK, MessageBoxImage.Warning);
            else grid.Items.Refresh();
        }
        catch (Exception ex) { MessageBox.Show($"붙여넣기를 처리하지 못했습니다. {ex.Message}", "엑셀 붙여넣기", MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    private async void RetryTargets_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: ScheduleRecord record } || DataContext is not MainViewModel vm) return;
        var targets = await vm.GetRetryableRecipientsAsync(record);
        if (targets.Count == 0)
        {
            MessageBox.Show("재시도할 수 있는 실패 또는 미발송 대상이 없습니다. 결과 미확인 대상은 중복 발송을 막기 위해 선택할 수 없습니다.", "재시도 대상", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var grid = new DataGrid
        {
            ItemsSource = targets,
            AutoGenerateColumns = false,
            CanUserAddRows = false,
            CanUserDeleteRows = false,
            SelectionMode = DataGridSelectionMode.Extended,
            HeadersVisibility = DataGridHeadersVisibility.Column,
            Margin = new Thickness(0, 10, 0, 10)
        };
        grid.Columns.Add(new DataGridCheckBoxColumn { Header = "선택", Binding = new Binding(nameof(RetryRecipientViewModel.IsSelected)) { Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged }, Width = 60 });
        grid.Columns.Add(new DataGridTextColumn { Header = "상태", Binding = new Binding(nameof(RetryRecipientViewModel.Status)), IsReadOnly = true, Width = 100 });
        grid.Columns.Add(new DataGridTextColumn { Header = "대화방", Binding = new Binding(nameof(RetryRecipientViewModel.Name)), IsReadOnly = true, Width = new DataGridLength(1, DataGridLengthUnitType.Star) });

        var dialog = new Window
        {
            Title = $"{record.RowOrder}번 메시지 · 재시도 대상 선택",
            Owner = this,
            Width = 520,
            Height = 440,
            MinWidth = 440,
            MinHeight = 330,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new DockPanel { Margin = new Thickness(14) }
        };
        var layout = (DockPanel)dialog.Content;
        var hint = new TextBlock { Text = "확실히 실패했거나 발송되지 않은 대상만 표시됩니다. 결과 미확인 대상은 중복 발송 방지를 위해 제외됩니다.", TextWrapping = TextWrapping.Wrap, Foreground = System.Windows.Media.Brushes.DimGray };
        DockPanel.SetDock(hint, Dock.Top); layout.Children.Add(hint);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var cancel = new Button { Content = "닫기", MinWidth = 88, Margin = new Thickness(0, 0, 8, 0), IsCancel = true };
        var retry = new Button { Content = "선택 대상 재시도", MinWidth = 130, IsDefault = true };
        retry.Click += (_, _) => dialog.DialogResult = true;
        buttons.Children.Add(cancel); buttons.Children.Add(retry); DockPanel.SetDock(buttons, Dock.Bottom); layout.Children.Add(buttons);
        layout.Children.Add(grid);
        if (dialog.ShowDialog() != true) return;
        grid.CommitEdit(DataGridEditingUnit.Cell, true); grid.CommitEdit(DataGridEditingUnit.Row, true);
        var chosen = targets.Where(x => x.IsSelected).Select(x => x.ChatId).ToArray();
        if (chosen.Length == 0)
        {
            MessageBox.Show("재시도 대상을 하나 이상 선택하세요.", "재시도 대상", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        await vm.RetryRecipientsAsync(record, chosen);
    }

    private void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_closeAccepted || DataContext is not MainViewModel vm || vm.OutstandingWorkCount == 0) return;
        var nextText = vm.NextPendingAt is { } next ? $"\n가장 가까운 예약: {next.ToLocalTime():yyyy-MM-dd HH:mm:ss}" : "";
        var result = MessageBox.Show($"남은 작업 대상 {vm.OutstandingWorkCount}건이 있습니다. 대기 예약, 발송 중, 결과 미확인 또는 미발송 대상이 포함됩니다.{nextText}\n프로그램을 종료하면 예약 시각에 자동 발송되지 않습니다. 종료하시겠습니까?\n\n예: 완전 종료 · 아니요: 종료 취소",
            "대기 예약 확인", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (result != MessageBoxResult.Yes) e.Cancel = true;
        else _closeAccepted = true;
    }
}
