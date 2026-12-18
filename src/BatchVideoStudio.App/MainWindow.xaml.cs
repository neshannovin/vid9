using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BatchVideoStudio.App.Controls;
using BatchVideoStudio.App.Models;
using BatchVideoStudio.App.Services;
using BatchVideoStudio.Core;
using Microsoft.Win32;

namespace BatchVideoStudio.App;

public partial class MainWindow : Window
{
    private readonly FfmpegService? _ffmpeg;
    private readonly Dictionary<string, ImageSource> _replacementImages = new(StringComparer.OrdinalIgnoreCase);
    private readonly Random _random = new();
    private CancellationTokenSource? _exportCancellation;
    private double _globalBoundary = CropGeometry.DefaultBoundaryPercent;
    private bool _settingBoundary;
    private bool _isExporting;

    public ObservableCollection<VideoItem> Sources { get; } = new();
    public ObservableCollection<ReplacementItem> ReplacementChoices { get; } = new();

    public MainWindow()
    {
        StartupDiagnostics.Write("MainWindow constructor entered.");
        InitializeComponent();
        StartupDiagnostics.Write("MainWindow InitializeComponent completed.");
        DataContext = this;
        OutputFolderText.Text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "BatchVideoStudio_Output");
        ReplacementChoices.Add(new ReplacementItem(string.Empty, "تخصیص خودکار", null));
        try
        {
            _ffmpeg = new FfmpegService();
        }
        catch (Exception exception)
        {
            ProgressLabel.Text = "ابزار پردازش پیدا نشد: " + exception.Message;
        }
        UpdateCounts();
        UpdateBoundaryText();
        StartupDiagnostics.Write(_ffmpeg is null
            ? "MainWindow constructor completed; FFmpeg tools were not found."
            : $"MainWindow constructor completed; FFmpeg={_ffmpeg.FfmpegPath}; FFprobe={_ffmpeg.FfprobePath}");
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            var workArea = SystemParameters.WorkArea;
            var targetWidth = Math.Min(1540, Math.Max(640, workArea.Width - 24));
            var targetHeight = Math.Min(980, Math.Max(520, workArea.Height - 24));
            MinWidth = Math.Min(960, targetWidth);
            MinHeight = Math.Min(640, targetHeight);
            Width = targetWidth;
            Height = targetHeight;
            Left = workArea.Left + Math.Max(0, (workArea.Width - Width) / 2);
            Top = workArea.Top + Math.Max(0, (workArea.Height - Height) / 2);
            StartupDiagnostics.Write($"Main window loaded. Size={Width:0}x{Height:0}; WorkArea={workArea.Width:0}x{workArea.Height:0}.");
        }
        catch (Exception exception)
        {
            StartupDiagnostics.Write("Could not apply responsive window sizing.", exception);
        }

        if (_ffmpeg is null)
        {
            ProgressLabel.Text = "ابزار FFmpeg پیدا نشد؛ پوشه tools را بررسی کنید.";
            StartupDiagnostics.Write("FFmpeg service unavailable at window load.");
            return;
        }

        ProgressLabel.Text = "در حال بررسی موتور پردازش ویدیو…";
        try
        {
            await _ffmpeg.ValidateToolsAsync();
            ProgressLabel.Text = "موتور پردازش ویدیو آماده است.";
            StartupDiagnostics.Write("FFmpeg and FFprobe self-check passed.");
        }
        catch (Exception exception)
        {
            ProgressLabel.Text = "خطا در اجرای FFmpeg؛ گزارش در پوشه LocalAppData ذخیره شد.";
            StartupDiagnostics.Write("FFmpeg/FFprobe self-check failed.", exception);
        }
    }

    private async void AddSources_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "انتخاب ویدیوهای اصلی",
            Filter = VideoFilter,
            Multiselect = true
        };
        if (dialog.ShowDialog(this) == true)
            await AddSourcePathsAsync(dialog.FileNames);
    }

    private async void AddReplacements_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "انتخاب ویدیوهای جایگزین",
            Filter = VideoFilter,
            Multiselect = true
        };
        if (dialog.ShowDialog(this) == true)
            await AddReplacementPathsAsync(dialog.FileNames);
    }

    private const string VideoFilter = "Video files|*.mp4;*.mov;*.mkv;*.avi;*.webm;*.m4v;*.wmv;*.flv;*.ts|All files|*.*";

    private async Task AddSourcePathsAsync(IEnumerable<string> paths)
    {
        if (!EnsureFfmpeg())
            return;

        var newItems = new List<VideoItem>();
        foreach (var path in paths.Where(File.Exists))
        {
            if (Sources.Any(item => string.Equals(item.Path, path, StringComparison.OrdinalIgnoreCase)))
                continue;
            var item = new VideoItem { Path = path, BoundaryPercent = _globalBoundary };
            item.PropertyChanged += VideoItem_PropertyChanged;
            Sources.Add(item);
            newItems.Add(item);
        }
        UpdateCounts();
        if (newItems.Count == 0)
            return;

        await LoadItemsInBackgroundAsync(newItems);
        ApplyAssignments(rerollRandom: true);
    }

    private async Task AddReplacementPathsAsync(IEnumerable<string> paths)
    {
        if (!EnsureFfmpeg())
            return;

        var newItems = new List<string>();
        foreach (var path in paths.Where(File.Exists))
        {
            if (ReplacementChoices.Any(item => string.Equals(item.Path, path, StringComparison.OrdinalIgnoreCase)))
                continue;
            newItems.Add(path);
        }
        if (newItems.Count == 0)
            return;

        await LoadReplacementItemsInBackgroundAsync(newItems);
        UpdateReplacementThumbnails();
        ApplyAssignments(rerollRandom: true);
        UpdateCounts();
    }

    private async Task LoadItemsInBackgroundAsync(IReadOnlyList<VideoItem> items)
    {
        if (_ffmpeg is null)
            return;

        using var semaphore = new SemaphoreSlim(3);
        var tasks = items.Select(async item =>
        {
            await semaphore.WaitAsync();
            try
            {
                var result = await Task.Run(async () =>
                {
                    var metadata = await _ffmpeg.ProbeAsync(item.Path);
                    var bytes = await _ffmpeg.ExtractThumbnailAsync(item.Path, metadata.DurationSeconds);
                    return (metadata, image: LoadImage(bytes));
                });
                item.DurationSeconds = result.metadata.DurationSeconds;
                item.Width = result.metadata.Width;
                item.Height = result.metadata.Height;
                item.FramesPerSecond = result.metadata.FramesPerSecond;
                item.Thumbnail = result.image;
                item.Status = "آماده";
                item.NotifyMetadataChanged();
            }
            catch (Exception exception)
            {
                item.LoadError = exception.Message;
                item.Status = "خطا در خواندن";
            }
            finally
            {
                semaphore.Release();
            }
        }).ToArray();
        await Task.WhenAll(tasks);
        UpdateCounts();
    }

    private async Task LoadReplacementItemsInBackgroundAsync(IReadOnlyList<string> paths)
    {
        if (_ffmpeg is null)
            return;

        using var semaphore = new SemaphoreSlim(3);
        var tasks = paths.Select(async path =>
        {
            await semaphore.WaitAsync();
            try
            {
                var image = await Task.Run(async () =>
                {
                    var metadata = await _ffmpeg.ProbeAsync(path);
                    var bytes = await _ffmpeg.ExtractThumbnailAsync(path, metadata.DurationSeconds);
                    return LoadImage(bytes);
                });
                ReplacementChoices.Add(new ReplacementItem(path, Path.GetFileName(path), image));
                _replacementImages[path] = image;
            }
            catch (Exception exception)
            {
                Dispatcher.Invoke(() =>
                    MessageBox.Show(this, $"امکان خواندن کلیپ جایگزین وجود نداشت:\n{path}\n\n{exception.Message}",
                        "خطای فایل", MessageBoxButton.OK, MessageBoxImage.Warning));
            }
            finally
            {
                semaphore.Release();
            }
        }).ToArray();
        await Task.WhenAll(tasks);
    }

    private static BitmapImage LoadImage(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes);
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = stream;
        image.EndInit();
        image.Freeze();
        return image;
    }

    private void VideoItem_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(VideoItem.ReplacementPath) && sender is VideoItem item)
            item.ReplacementThumbnail = _replacementImages.TryGetValue(item.ReplacementPath, out var image) ? image : null;
    }

    private void UpdateReplacementThumbnails()
    {
        foreach (var item in Sources)
            item.ReplacementThumbnail = _replacementImages.TryGetValue(item.ReplacementPath, out var image) ? image : null;
    }

    private void AssignmentModeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded)
            ApplyAssignments(rerollRandom: true);
    }

    private void ApplyAssignments(bool rerollRandom)
    {
        var files = ReplacementChoices.Where(item => !string.IsNullOrWhiteSpace(item.Path)).ToList();
        if (files.Count == 0)
        {
            foreach (var source in Sources)
            {
                source.ReplacementPath = string.Empty;
                source.ReplacementThumbnail = null;
            }
            return;
        }

        var mode = SelectedTag(AssignmentModeCombo, "random");
        for (var index = 0; index < Sources.Count; index++)
        {
            var source = Sources[index];
            switch (mode)
            {
                case "random":
                    if (rerollRandom || files.All(file => !string.Equals(file.Path, source.ReplacementPath, StringComparison.OrdinalIgnoreCase)))
                        source.ReplacementPath = files[_random.Next(files.Count)].Path;
                    break;
                case "cycle":
                    source.ReplacementPath = files[index % files.Count].Path;
                    break;
                case "mixed":
                    if (files.All(file => !string.Equals(file.Path, source.ReplacementPath, StringComparison.OrdinalIgnoreCase)))
                        source.ReplacementPath = files[_random.Next(files.Count)].Path;
                    break;
                case "manual":
                    if (files.All(file => !string.Equals(file.Path, source.ReplacementPath, StringComparison.OrdinalIgnoreCase)))
                        source.ReplacementPath = string.Empty;
                    break;
            }
        }
        UpdateReplacementThumbnails();
    }

    private void Reassign_Click(object sender, RoutedEventArgs e)
    {
        ApplyAssignments(rerollRandom: true);
        ProgressLabel.Text = "تخصیص کلیپ‌های جایگزین به‌روزرسانی شد.";
    }

    private void GlobalBoundarySlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_settingBoundary || !IsLoaded)
            return;
        SetGlobalBoundary(e.NewValue);
    }

    private void BoundaryPreset_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string value } && double.TryParse(value, System.Globalization.CultureInfo.InvariantCulture, out var boundary))
            SetGlobalBoundary(boundary);
    }

    private void SetGlobalBoundary(double value)
    {
        _globalBoundary = CropGeometry.ClampBoundary(value);
        _settingBoundary = true;
        GlobalBoundarySlider.Value = _globalBoundary;
        _settingBoundary = false;
        foreach (var item in Sources)
        {
            item.HasBoundaryOverride = false;
            item.BoundaryPercent = _globalBoundary;
            if (item.Status == "مرز اختصاصی")
                item.Status = "آماده";
        }
        UpdateBoundaryText();
    }

    private void UpdateBoundaryText() => BoundaryValueText.Text = $"{_globalBoundary:0.0}%";

    private void Preview_BoundaryChanged(object sender, BoundaryChangedEventArgs e)
    {
        if (sender is not VideoPreviewControl preview || preview.DataContext is not VideoItem item)
            return;

        if (e.IsLocal)
        {
            item.HasBoundaryOverride = true;
            item.BoundaryPercent = e.Value;
            item.Status = "مرز اختصاصی";
        }
        else
        {
            SetGlobalBoundary(e.Value);
        }
    }

    private void ResetItemBoundary_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: VideoItem item })
        {
            item.HasBoundaryOverride = false;
            item.BoundaryPercent = _globalBoundary;
            item.Status = "آماده";
        }
    }

    private void ResolutionCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (CustomSizePanel is null || ResolutionCombo.SelectedItem is not ComboBoxItem item)
            return;
        var tag = item.Tag?.ToString() ?? "720x1280";
        CustomSizePanel.Visibility = tag == "custom" ? Visibility.Visible : Visibility.Collapsed;
        if (tag != "custom")
        {
            var parts = tag.Split('x');
            if (parts.Length == 2)
            {
                OutputWidthText.Text = parts[0];
                OutputHeightText.Text = parts[1];
            }
        }
    }

    private void ChooseOutputFolder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "انتخاب پوشه ذخیره خروجی‌ها" };
        if (dialog.ShowDialog(this) == true)
            OutputFolderText.Text = dialog.FolderName;
    }

    private async void StartExport_Click(object sender, RoutedEventArgs e)
    {
        if (_isExporting)
            return;
        if (!EnsureFfmpeg())
            return;
        if (Sources.Count == 0)
        {
            MessageBox.Show(this, "ابتدا ویدیوهای اصلی را اضافه کنید.", "فهرست خالی", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (ReplacementChoices.Count <= 1)
        {
            MessageBox.Show(this, "ابتدا حداقل یک ویدیوی جایگزین اضافه کنید.", "فهرست جایگزین خالی", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        ApplyAssignments(rerollRandom: false);
        var mode = SelectedTag(AssignmentModeCombo, "random");
        var replacements = ReplacementChoices.Where(item => !string.IsNullOrWhiteSpace(item.Path)).ToList();
        var jobs = new List<ExportJob>();
        var reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var outputFolder = OutputFolderText.Text.Trim();
        if (string.IsNullOrWhiteSpace(outputFolder))
        {
            MessageBox.Show(this, "پوشه خروجی را انتخاب کنید.", "مسیر خروجی", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (!TryGetOutputSize(out var outputWidth, out var outputHeight))
        {
            MessageBox.Show(this, "ابعاد خروجی معتبر نیست. عرض و ارتفاع باید عدد زوج و حداقل ۲۴۰ باشند.", "ابعاد خروجی", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            Directory.CreateDirectory(outputFolder);
        }
        catch (Exception exception)
        {
            MessageBox.Show(this, exception.Message, "ساخت پوشه خروجی ناموفق بود", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }
        for (var index = 0; index < Sources.Count; index++)
        {
            var source = Sources[index];
            if (source.LoadError is not null || source.DurationSeconds <= 0)
            {
                MessageBox.Show(this, $"اطلاعات ویدیوی زیر قابل خواندن نیست:\n{source.Path}\n\n{source.LoadError}", "خطای ویدیو", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string replacementPath;
            if (mode == "random")
            {
                replacementPath = replacements[_random.Next(replacements.Count)].Path;
                source.ReplacementPath = replacementPath;
            }
            else if (mode == "cycle")
            {
                replacementPath = replacements[index % replacements.Count].Path;
                source.ReplacementPath = replacementPath;
            }
            else if (mode == "manual")
            {
                replacementPath = source.ReplacementPath;
                if (string.IsNullOrWhiteSpace(replacementPath) || !File.Exists(replacementPath))
                {
                    MessageBox.Show(this, $"برای این ویدیو کلیپ جایگزین انتخاب نشده است:\n{source.Name}", "تخصیص ناقص", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
            }
            else
            {
                replacementPath = replacements.Any(item => string.Equals(item.Path, source.ReplacementPath, StringComparison.OrdinalIgnoreCase))
                    ? source.ReplacementPath
                    : replacements[_random.Next(replacements.Count)].Path;
                source.ReplacementPath = replacementPath;
            }

            if (!File.Exists(replacementPath))
            {
                MessageBox.Show(this, $"فایل جایگزین پیدا نشد:\n{replacementPath}", "خطای فایل", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var outputPath = GetUniqueOutputPath(outputFolder, source.Path, reserved);
            jobs.Add(new ExportJob(source.Path, replacementPath, outputPath, source.DurationSeconds,
                source.HasBoundaryOverride ? source.BoundaryPercent : _globalBoundary));
            source.Status = "در صف خروجی";
            source.Progress = 0;
        }
        UpdateReplacementThumbnails();

        var fps = int.Parse(SelectedTag(FpsCombo, "30"), System.Globalization.CultureInfo.InvariantCulture);
        var quality = Enum.TryParse<QualityMode>(SelectedTag(QualityCombo, "Balanced"), out var parsedQuality)
            ? parsedQuality : QualityMode.Balanced;
        var preferHardware = SelectedTag(EncoderCombo, "auto") == "auto";
        var settings = new ExportSettings(outputWidth, outputHeight, fps, quality, preferHardware);

        _isExporting = true;
        _exportCancellation = new CancellationTokenSource();
        SetExportControls(enabled: false);
        CancelExportButton.IsEnabled = true;
        OverallProgressBar.Value = 0;
        ProgressPercentText.Text = "۰٪";
        ProgressLabel.Text = "در حال آماده‌سازی موتور پردازش…";

        var progress = new Progress<ExportProgress>(UpdateExportProgress);
        Action<string> log = message => Dispatcher.InvokeAsync(() => ProgressLabel.Text = message);
        try
        {
            var result = await _ffmpeg!.ExportBatchAsync(jobs, settings, progress, log, _exportCancellation.Token);
            if (result.Cancelled)
            {
                ProgressLabel.Text = $"پردازش لغو شد؛ {result.Succeeded} فایل کامل شد.";
                MessageBox.Show(this, $"پردازش لغو شد.\nفایل‌های کامل‌شده: {result.Succeeded}", "لغو پردازش", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            else if (result.Failed > 0)
            {
                ProgressLabel.Text = $"پایان با خطا؛ موفق: {result.Succeeded} · ناموفق: {result.Failed}";
                var details = string.Join("\n\n", result.Errors.Take(8));
                MessageBox.Show(this, $"پردازش تمام شد، اما {result.Failed} فایل خطا داشت.\n\n{details}", "گزارش خروجی", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            else
            {
                OverallProgressBar.Value = 100;
                ProgressPercentText.Text = "۱۰۰٪";
                ProgressLabel.Text = $"با موفقیت تمام شد؛ {result.Succeeded} ویدیو ذخیره شد.";
                MessageBox.Show(this, $"خروجی‌گیری با موفقیت تمام شد.\nتعداد فایل‌ها: {result.Succeeded}\n\n{outputFolder}",
                    "پایان خروجی‌گیری", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }
        catch (OperationCanceledException)
        {
            ProgressLabel.Text = "عملیات لغو شد.";
        }
        catch (Exception exception)
        {
            ProgressLabel.Text = "خطا در خروجی‌گیری";
            MessageBox.Show(this, exception.Message, "خطای خروجی‌گیری", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            foreach (var source in Sources)
                if (source.LoadError is null)
                    source.Status = "آماده";
            _exportCancellation?.Dispose();
            _exportCancellation = null;
            _isExporting = false;
            SetExportControls(enabled: true);
            CancelExportButton.IsEnabled = false;
        }
    }

    private void UpdateExportProgress(ExportProgress update)
    {
        var source = Sources.FirstOrDefault(item => string.Equals(item.Path, update.SourcePath, StringComparison.OrdinalIgnoreCase));
        if (source is not null)
        {
            source.Progress = update.JobPercent;
            source.Status = update.JobPercent >= 99.9 ? "در حال نهایی‌سازی" : "در حال پردازش";
        }
        var overall = ((update.JobIndex - 1) + update.JobPercent / 100.0) / Math.Max(1, update.JobCount) * 100.0;
        OverallProgressBar.Value = Math.Clamp(overall, 0, 100);
        ProgressPercentText.Text = $"{overall:0}%";
        ProgressLabel.Text = $"{Path.GetFileName(update.SourcePath)} · {update.Message}";
    }

    private void SetExportControls(bool enabled)
    {
        StartExportButton.IsEnabled = enabled;
        GlobalBoundarySlider.IsEnabled = enabled;
        AssignmentModeCombo.IsEnabled = enabled;
        ResolutionCombo.IsEnabled = enabled;
        FpsCombo.IsEnabled = enabled;
        EncoderCombo.IsEnabled = enabled;
        QualityCombo.IsEnabled = enabled;
        AddSourcesButton.IsEnabled = enabled;
        AddReplacementsButton.IsEnabled = enabled;
        OpenProjectButton.IsEnabled = enabled;
        SaveProjectButton.IsEnabled = enabled;
        ClearAllButton.IsEnabled = enabled;
        ReassignButton.IsEnabled = enabled;
        ChooseOutputFolderButton.IsEnabled = enabled;
        SourcesItemsControl.IsEnabled = enabled;
        CustomSizePanel.IsEnabled = enabled;
    }

    private void CancelExport_Click(object sender, RoutedEventArgs e) => _exportCancellation?.Cancel();

    private bool TryGetOutputSize(out int width, out int height)
    {
        width = 0;
        height = 0;
        return int.TryParse(OutputWidthText.Text, out width) && int.TryParse(OutputHeightText.Text, out height) &&
               width >= 240 && height >= 240 && width % 2 == 0 && height % 2 == 0 && width <= 7680 && height <= 7680;
    }

    private static string GetUniqueOutputPath(string folder, string sourcePath, HashSet<string> reserved)
    {
        var stem = Path.GetFileNameWithoutExtension(sourcePath);
        var candidate = Path.Combine(folder, $"{stem}_edited.mp4");
        var suffix = 2;
        while (File.Exists(candidate) || reserved.Contains(candidate))
        {
            candidate = Path.Combine(folder, $"{stem}_edited_{suffix}.mp4");
            suffix++;
        }
        reserved.Add(candidate);
        return candidate;
    }

    private void UpdateCounts()
    {
        SourceCountText.Text = $"{Sources.Count} ویدیوی اصلی · {Math.Max(0, ReplacementChoices.Count - 1)} جایگزین";
    }

    private bool EnsureFfmpeg()
    {
        if (_ffmpeg is not null)
            return true;
        MessageBox.Show(this, "FFmpeg و FFprobe در پوشه tools پیدا نشدند. ZIP نسخه Portable را کامل استخراج کنید و پوشه tools را کنار فایل BatchVideoStudio.exe نگه دارید.",
            "موتور پردازش موجود نیست", MessageBoxButton.OK, MessageBoxImage.Error);
        return false;
    }

    private static string SelectedTag(ComboBox combo, string fallback)
    {
        return combo.SelectedItem is ComboBoxItem item ? item.Tag?.ToString() ?? fallback : fallback;
    }

    private async void SaveProject_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            Title = "ذخیره پروژه Batch Video Studio",
            Filter = "Batch Video Studio Project|*.bvsproj",
            FileName = "VideoProject.bvsproj"
        };
        if (dialog.ShowDialog(this) != true)
            return;

        var project = new ProjectDocument
        {
            SourcePaths = Sources.Select(item => item.Path).ToList(),
            ReplacementPaths = ReplacementChoices.Where(item => !string.IsNullOrWhiteSpace(item.Path)).Select(item => item.Path).ToList(),
            OutputFolder = OutputFolderText.Text,
            OutputWidth = int.TryParse(OutputWidthText.Text, out var width) ? width : 720,
            OutputHeight = int.TryParse(OutputHeightText.Text, out var height) ? height : 1280,
            FramesPerSecond = int.Parse(SelectedTag(FpsCombo, "30")),
            GlobalBoundaryPercent = _globalBoundary,
            AssignmentMode = SelectedTag(AssignmentModeCombo, "random"),
            Quality = SelectedTag(QualityCombo, "Balanced"),
            PreferHardwareEncoder = SelectedTag(EncoderCombo, "auto") == "auto",
            BoundaryOverrides = Sources.Where(item => item.HasBoundaryOverride).ToDictionary(item => item.Path, item => item.BoundaryPercent, StringComparer.OrdinalIgnoreCase),
            ManualAssignments = Sources.Where(item => !string.IsNullOrWhiteSpace(item.ReplacementPath)).ToDictionary(item => item.Path, item => item.ReplacementPath, StringComparer.OrdinalIgnoreCase)
        };
        try
        {
            await File.WriteAllTextAsync(dialog.FileName, JsonSerializer.Serialize(project, new JsonSerializerOptions { WriteIndented = true }));
            ProgressLabel.Text = "پروژه ذخیره شد: " + dialog.FileName;
        }
        catch (Exception exception)
        {
            MessageBox.Show(this, exception.Message, "ذخیره پروژه ناموفق بود", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void OpenProject_Click(object sender, RoutedEventArgs e)
    {
        if (!EnsureFfmpeg())
            return;
        var dialog = new OpenFileDialog { Title = "باز کردن پروژه", Filter = "Batch Video Studio Project|*.bvsproj" };
        if (dialog.ShowDialog(this) != true)
            return;

        try
        {
            var json = await File.ReadAllTextAsync(dialog.FileName);
            var project = JsonSerializer.Deserialize<ProjectDocument>(json) ?? throw new InvalidDataException("فایل پروژه معتبر نیست.");
            ClearLists();
            _globalBoundary = CropGeometry.ClampBoundary(project.GlobalBoundaryPercent);
            SetGlobalBoundary(_globalBoundary);
            OutputFolderText.Text = project.OutputFolder;
            OutputWidthText.Text = project.OutputWidth.ToString();
            OutputHeightText.Text = project.OutputHeight.ToString();
            SelectComboTag(AssignmentModeCombo, project.AssignmentMode);
            SelectComboTag(FpsCombo, project.FramesPerSecond.ToString());
            SelectComboTag(QualityCombo, project.Quality);
            SelectComboTag(EncoderCombo, project.PreferHardwareEncoder ? "auto" : "cpu");
            SelectResolution(project.OutputWidth, project.OutputHeight);

            await AddSourcePathsAsync(project.SourcePaths);
            await AddReplacementPathsAsync(project.ReplacementPaths);

            foreach (var item in Sources)
            {
                if (project.BoundaryOverrides.TryGetValue(item.Path, out var boundary))
                {
                    item.HasBoundaryOverride = true;
                    item.BoundaryPercent = boundary;
                    item.Status = "مرز اختصاصی";
                }
                if (project.ManualAssignments.TryGetValue(item.Path, out var replacement))
                    item.ReplacementPath = replacement;
            }
            UpdateReplacementThumbnails();
            ProgressLabel.Text = "پروژه بارگذاری شد: " + Path.GetFileName(dialog.FileName);
        }
        catch (Exception exception)
        {
            MessageBox.Show(this, exception.Message, "خطا در باز کردن پروژه", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void SelectResolution(int width, int height)
    {
        var tag = $"{width}x{height}";
        var found = ResolutionCombo.Items.Cast<ComboBoxItem>().FirstOrDefault(item => item.Tag?.ToString() == tag);
        if (found is not null)
            ResolutionCombo.SelectedItem = found;
        else
        {
            ResolutionCombo.SelectedIndex = 3;
            OutputWidthText.Text = width.ToString();
            OutputHeightText.Text = height.ToString();
        }
    }

    private static void SelectComboTag(ComboBox combo, string tag)
    {
        var item = combo.Items.Cast<ComboBoxItem>().FirstOrDefault(candidate => candidate.Tag?.ToString() == tag);
        if (item is not null)
            combo.SelectedItem = item;
    }

    private void RemoveItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: VideoItem item })
        {
            item.PropertyChanged -= VideoItem_PropertyChanged;
            Sources.Remove(item);
            UpdateCounts();
            ApplyAssignments(rerollRandom: false);
        }
    }

    private void ClearAll_Click(object sender, RoutedEventArgs e)
    {
        if (_isExporting)
            return;
        if (MessageBox.Show(this, "تمام ویدیوهای اصلی و جایگزین از فهرست حذف شوند؟ فایل‌های اصلی حذف نمی‌شوند.",
                "پاک‌سازی", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;
        ClearLists();
        ProgressLabel.Text = "فهرست‌ها پاک شدند.";
    }

    private void ClearLists()
    {
        foreach (var item in Sources)
            item.PropertyChanged -= VideoItem_PropertyChanged;
        Sources.Clear();
        ReplacementChoices.Clear();
        ReplacementChoices.Add(new ReplacementItem(string.Empty, "تخصیص خودکار", null));
        _replacementImages.Clear();
        UpdateCounts();
    }
}
