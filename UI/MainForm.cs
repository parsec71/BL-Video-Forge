using System.Globalization;
using BLVideoForge.Core;
using BLVideoForge.Localization;
using BLVideoForge.Models;

namespace BLVideoForge.UI;

internal sealed class TargetPathEventArgs : EventArgs
{
    public TargetPathEventArgs(string path, TargetMode mode)
    {
        Path = path;
        Mode = mode;
    }

    public string Path { get; }
    public TargetMode Mode { get; }
}

internal sealed class PlayerSeekEventArgs : EventArgs
{
    public PlayerSeekEventArgs(double seconds, bool exact)
    {
        Seconds = seconds;
        Exact = exact;
    }

    public double Seconds { get; }
    public bool Exact { get; }
}

internal sealed class BufferedLabel : Label
{
    public BufferedLabel()
    {
        BackColor = SystemColors.Control;
        SetStyle(
            ControlStyles.UserPaint |
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer,
            true);
    }
}

internal sealed class MainForm : Form
{
    private readonly PortableSettings _settings;
    private readonly AppState _state = new();
    private readonly System.Windows.Forms.Timer _mediaTimer = new();

    private readonly Font _percentFont = new("Segoe UI", 10F, FontStyle.Bold);
    private readonly Font _startFont = new("Segoe UI", 9F, FontStyle.Bold);
    private readonly Font _logFont = new("Consolas", 8F);
    private readonly Font _timeFont = new("Consolas", 9F);
    private readonly Font _selectedTimeFont = new("Segoe UI", 9F, FontStyle.Bold);
    private Icon? _ownedIcon;
    private bool _isRendering;
    private bool _resourcesDisposed;

#if DEBUG
    internal int FullRenderPassCountForDiagnostics { get; private set; }
#endif

    private readonly Label _targetLabel = new();
    private readonly Label _languageLabel = new();
    private readonly ComboBox _languageCombo = new();
    private readonly TextBox _targetTextBox = new();
    private readonly Button _folderButton = new();
    private readonly Button _fileButton = new();

    private readonly GroupBox _folderModeGroup = new();
    private readonly Label _folderPercentLabel = new();
    private readonly TrackBar _folderPercentTrack = new();
    private readonly Label _folderPercentValueLabel = new();

    private readonly GroupBox _compatibilityGroup = new();
    private readonly CheckBox _transcodeCheckBox = new();
    private readonly Button _externalCoverButton = new();
    private readonly Button _clearExternalCoverButton = new();
    private readonly Label _externalCoverLabel = new();

    private readonly Label _statusLabel = new BufferedLabel();
    private readonly Label _progressInfoLabel = new BufferedLabel();
    private readonly Panel _progressTrackPanel = new();
    private readonly Panel _progressFillPanel = new();
    private readonly Button _startButton = new();
    private readonly Button _cancelButton = new();
    private readonly Label _logLabel = new();
    private readonly TextBox _logTextBox = new();
    private readonly Button _aboutButton = new();

    private readonly GroupBox _playerGroup = new();
    private readonly Panel _videoPanel = new();
    private readonly Button _playButton = new();
    private readonly Label _playerTimeLabel = new BufferedLabel();
    private readonly CheckBox _soundCheckBox = new();
    private readonly TrackBar _seekBar = new();
    private readonly Button _previousFrameButton = new();
    private readonly Button _nextFrameButton = new();
    private readonly Button _chooseFrameButton = new();
    private readonly Label _coarseStepLabel = new();
    private readonly Label _playerStateLabel = new();
    private readonly PictureBox _selectedPictureBox = new();
    private readonly Label _selectedTimeLabel = new();
    private readonly Label _selectedInfoLabel = new();

    private readonly GroupBox _sliceGroup = new();
    private readonly Button _sliceStartButton = new();
    private readonly Label _sliceStartLabel = new();
    private readonly Button _sliceEndButton = new();
    private readonly Label _sliceEndLabel = new();
    private readonly RadioButton _fastSliceRadio = new();
    private readonly RadioButton _exactSliceRadio = new();
    private readonly Button _clearSliceButton = new();
    private readonly Label _hintLabel = new();

    internal event EventHandler<TargetPathEventArgs>? TargetSelected;
    internal event EventHandler? StartRequested;
    internal event EventHandler? CancelRequested;
    internal event EventHandler? ExternalCoverChanged;
    internal event EventHandler? PlayPauseRequested;
    internal event EventHandler? SoundChanged;
    internal event EventHandler<PlayerSeekEventArgs>? PlayerSeekRequested;
    internal event EventHandler? PreviousFrameRequested;
    internal event EventHandler? NextFrameRequested;
    internal event EventHandler? ChooseFrameRequested;
    internal event EventHandler? SliceStartRequested;
    internal event EventHandler? SliceEndRequested;
    internal event EventHandler? SliceCleared;
    internal event EventHandler? PlayerPositionPollRequested;

    public MainForm(PortableSettings settings)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));

        AutoScaleMode = AutoScaleMode.Dpi;
        Size = new Size(1090, 880);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        KeyPreview = true;
        AllowDrop = true;

        _ownedIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        if (_ownedIcon != null)
        {
            Icon = _ownedIcon;
        }

        BuildLayout();
        _folderPercentTrack.Value = Math.Max(1, Math.Min(99, _settings.FolderFramePercent));
        _transcodeCheckBox.Checked = _settings.AllowTranscode;
        _languageCombo.SelectedIndex = string.Equals(_settings.Language, "en", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        WireEvents();

        Localizer.LanguageChanged += HandleLanguageChanged;
        FormClosed += HandleFormClosed;
        ApplyStaticLanguage();
        RenderState();
    }

    internal Panel VideoHostPanel => _videoPanel;
    internal IntPtr VideoHostHandle => _videoPanel.Handle;
    internal string TargetPath => _state.TargetPath;
    internal TargetMode TargetMode => _state.TargetMode;
    internal int FolderFramePercent => _folderPercentTrack.Value;
    internal bool AllowTranscode => _transcodeCheckBox.Checked && _state.CanTranscode;
    internal bool ExactSlice => _exactSliceRadio.Checked;
    internal bool SoundEnabled => _soundCheckBox.Checked;
    internal string ExternalCoverPath => _state.ExternalCoverPath;
    internal double CurrentPlayerSeconds => _state.PlayerPositionSeconds;
    internal double? SelectedFrameSeconds => _state.SelectedFrameSeconds;
    internal double? SliceStartSeconds => _state.SliceStartSeconds;
    internal double? SliceEndSeconds => _state.SliceEndSeconds;

    private void BuildLayout()
    {
        _targetLabel.SetBounds(20, 15, 700, 20);

        _languageLabel.SetBounds(885, 13, 70, 20);
        _languageLabel.TextAlign = ContentAlignment.MiddleRight;

        _languageCombo.SetBounds(960, 10, 70, 24);
        _languageCombo.DropDownStyle = ComboBoxStyle.DropDownList;
        _languageCombo.Items.AddRange(new object[] { "RU", "EN" });

        _targetTextBox.SetBounds(20, 38, 810, 23);
        _targetTextBox.ReadOnly = true;

        _folderButton.SetBounds(840, 37, 90, 25);
        _fileButton.SetBounds(940, 37, 90, 25);

        BuildFolderModeGroup();
        BuildCompatibilityGroup();
        BuildProgressAndLogArea();
        BuildPlayerGroup();

        _hintLabel.SetBounds(20, 810, 1030, 20);
        _hintLabel.ForeColor = Color.Gray;

        Controls.AddRange(new Control[]
        {
            _targetLabel,
            _languageLabel,
            _languageCombo,
            _targetTextBox,
            _folderButton,
            _fileButton,
            _folderModeGroup,
            _compatibilityGroup,
            _statusLabel,
            _progressInfoLabel,
            _progressTrackPanel,
            _startButton,
            _cancelButton,
            _logLabel,
            _logTextBox,
            _playerGroup,
            _hintLabel,
            _aboutButton
        });

        AcceptButton = _startButton;
    }

    private void BuildFolderModeGroup()
    {
        _folderModeGroup.SetBounds(20, 80, 500, 115);

        _folderPercentLabel.SetBounds(15, 25, 360, 20);

        _folderPercentTrack.SetBounds(15, 48, 375, 45);
        _folderPercentTrack.Minimum = 1;
        _folderPercentTrack.Maximum = 99;
        _folderPercentTrack.Value = 20;
        _folderPercentTrack.TickFrequency = 10;
        _folderPercentTrack.LargeChange = 10;
        _folderPercentTrack.SmallChange = 1;

        _folderPercentValueLabel.SetBounds(405, 54, 60, 22);
        _folderPercentValueLabel.Font = _percentFont;

        _folderModeGroup.Controls.AddRange(new Control[]
        {
            _folderPercentLabel,
            _folderPercentTrack,
            _folderPercentValueLabel
        });
    }

    private void BuildCompatibilityGroup()
    {
        _compatibilityGroup.SetBounds(20, 200, 500, 120);

        _transcodeCheckBox.SetBounds(15, 24, 460, 22);

        _externalCoverButton.SetBounds(15, 54, 160, 28);
        _clearExternalCoverButton.SetBounds(182, 54, 75, 28);

        _externalCoverLabel.SetBounds(15, 88, 465, 20);
        _externalCoverLabel.ForeColor = Color.DimGray;

        _compatibilityGroup.Controls.AddRange(new Control[]
        {
            _transcodeCheckBox,
            _externalCoverButton,
            _clearExternalCoverButton,
            _externalCoverLabel
        });
    }

    private void BuildProgressAndLogArea()
    {
        _statusLabel.SetBounds(20, 330, 500, 38);

        _progressInfoLabel.SetBounds(20, 372, 500, 18);
        _progressInfoLabel.ForeColor = Color.DimGray;

        _progressTrackPanel.SetBounds(20, 393, 500, 8);
        _progressTrackPanel.BackColor = Color.Gainsboro;

        _progressFillPanel.SetBounds(0, 0, 0, 8);
        _progressFillPanel.BackColor = Color.DimGray;
        _progressTrackPanel.Controls.Add(_progressFillPanel);

        _startButton.SetBounds(20, 409, 330, 45);
        _startButton.Font = _startFont;

        _cancelButton.SetBounds(360, 409, 160, 45);

        _aboutButton.SetBounds(390, 461, 130, 26);

        _logLabel.SetBounds(20, 469, 100, 20);

        _logTextBox.SetBounds(20, 492, 500, 280);
        _logTextBox.Multiline = true;
        _logTextBox.ScrollBars = ScrollBars.Vertical;
        _logTextBox.ReadOnly = true;
        _logTextBox.Font = _logFont;
    }

    private void BuildPlayerGroup()
    {
        _playerGroup.SetBounds(550, 80, 500, 685);

        _videoPanel.SetBounds(15, 25, 470, 264);
        _videoPanel.BackColor = Color.Black;
        _videoPanel.BorderStyle = BorderStyle.FixedSingle;

        _playButton.SetBounds(15, 300, 60, 30);

        _playerTimeLabel.SetBounds(90, 306, 250, 20);
        _playerTimeLabel.Font = _timeFont;

        _soundCheckBox.SetBounds(400, 305, 70, 20);

        _seekBar.SetBounds(15, 332, 470, 35);
        _seekBar.Minimum = 0;
        _seekBar.Maximum = 10000;
        _seekBar.Value = 0;
        _seekBar.TickStyle = TickStyle.None;
        _seekBar.SmallChange = 5;
        _seekBar.LargeChange = 100;

        _previousFrameButton.SetBounds(15, 374, 90, 30);
        _nextFrameButton.SetBounds(115, 374, 90, 30);
        _chooseFrameButton.SetBounds(220, 374, 265, 30);

        _coarseStepLabel.SetBounds(15, 411, 190, 18);
        _coarseStepLabel.ForeColor = Color.Gray;

        _playerStateLabel.SetBounds(220, 411, 265, 18);
        _playerStateLabel.TextAlign = ContentAlignment.TopRight;
        _playerStateLabel.ForeColor = Color.Gray;

        _selectedPictureBox.SetBounds(15, 425, 180, 101);
        _selectedPictureBox.SizeMode = PictureBoxSizeMode.Zoom;
        _selectedPictureBox.BackColor = Color.Black;
        _selectedPictureBox.BorderStyle = BorderStyle.FixedSingle;

        _selectedTimeLabel.SetBounds(210, 432, 270, 22);
        _selectedTimeLabel.Font = _selectedTimeFont;

        _selectedInfoLabel.SetBounds(210, 458, 270, 62);
        _selectedInfoLabel.ForeColor = Color.DimGray;

        BuildSliceGroup();

        _playerGroup.Controls.AddRange(new Control[]
        {
            _videoPanel,
            _playButton,
            _playerTimeLabel,
            _soundCheckBox,
            _seekBar,
            _previousFrameButton,
            _nextFrameButton,
            _chooseFrameButton,
            _coarseStepLabel,
            _playerStateLabel,
            _selectedPictureBox,
            _selectedTimeLabel,
            _selectedInfoLabel,
            _sliceGroup
        });
    }

    private void BuildSliceGroup()
    {
        _sliceGroup.SetBounds(15, 535, 470, 135);

        _sliceStartButton.SetBounds(12, 22, 140, 28);
        _sliceStartLabel.SetBounds(12, 50, 140, 20);
        _sliceStartLabel.Font = _timeFont;
        _sliceStartLabel.TextAlign = ContentAlignment.MiddleCenter;

        _sliceEndButton.SetBounds(318, 22, 140, 28);
        _sliceEndLabel.SetBounds(318, 50, 140, 20);
        _sliceEndLabel.Font = _timeFont;
        _sliceEndLabel.TextAlign = ContentAlignment.MiddleCenter;

        _fastSliceRadio.SetBounds(12, 72, 440, 20);
        _fastSliceRadio.Checked = true;

        _exactSliceRadio.SetBounds(12, 105, 285, 20);

        _clearSliceButton.SetBounds(330, 102, 120, 26);

        _sliceGroup.Controls.AddRange(new Control[]
        {
            _sliceStartButton,
            _sliceStartLabel,
            _sliceEndButton,
            _sliceEndLabel,
            _fastSliceRadio,
            _exactSliceRadio,
            _clearSliceButton
        });
    }

    private bool preferencesChanged;
    private void WireEvents()
    {
        _languageCombo.SelectedIndexChanged += HandleLanguageSelectionChanged;
        _folderPercentTrack.ValueChanged += (_, _) =>
        {
            if (!_isRendering) preferencesChanged=true;
            _settings.FolderFramePercent = _folderPercentTrack.Value;
            RenderState();
        };
        _transcodeCheckBox.CheckedChanged += (_, _) =>
        {
            if (!_isRendering)
            {
                preferencesChanged=true;
                _settings.AllowTranscode = _transcodeCheckBox.Checked;
            }
        };

        _folderButton.Click += (_, _) => SelectFolder();
        _fileButton.Click += (_, _) => SelectFile();
        _externalCoverButton.Click += (_, _) => SelectExternalCover();
        _clearExternalCoverButton.Click += (_, _) =>
        {
            _state.ExternalCoverPath = string.Empty;
            RenderState();
            ExternalCoverChanged?.Invoke(this, EventArgs.Empty);
        };

        _aboutButton.Click += (_, _) =>
        {
            if (_state.IsProcessing)
            {
                return;
            }

            using (var about = new AboutForm())
            {
                about.ShowDialog(this);
            }
        };

        _startButton.Click += (_, _) => StartRequested?.Invoke(this, EventArgs.Empty);
        _cancelButton.Click += (_, _) => CancelRequested?.Invoke(this, EventArgs.Empty);
        _playButton.Click += (_, _) => PlayPauseRequested?.Invoke(this, EventArgs.Empty);
        _soundCheckBox.CheckedChanged += (_, _) => SoundChanged?.Invoke(this, EventArgs.Empty);
        _previousFrameButton.Click += (_, _) => PreviousFrameRequested?.Invoke(this, EventArgs.Empty);
        _nextFrameButton.Click += (_, _) => NextFrameRequested?.Invoke(this, EventArgs.Empty);
        _chooseFrameButton.Click += (_, _) => ChooseFrameRequested?.Invoke(this, EventArgs.Empty);

        _seekBar.MouseDown += (_, _) =>
        {
            _state.UserScrubbing = true;
            RenderState();
        };
        _seekBar.Scroll += (_, _) => RaiseSeekRequested(exact: false);
        _seekBar.MouseUp += (_, _) =>
        {
            _state.UserScrubbing = false;
            RaiseSeekRequested(exact: true);
            RenderState();
        };

        _sliceStartButton.Click += (_, _) =>
        {
            if (_state.MediaReady)
            {
                _state.SliceStartSeconds = _state.PlayerPositionSeconds;
                RenderState();
            }
            SliceStartRequested?.Invoke(this, EventArgs.Empty);
        };
        _sliceEndButton.Click += (_, _) =>
        {
            if (_state.MediaReady)
            {
                _state.SliceEndSeconds = _state.PlayerPositionSeconds;
                RenderState();
            }
            SliceEndRequested?.Invoke(this, EventArgs.Empty);
        };
        _clearSliceButton.Click += (_, _) =>
        {
            _state.SliceStartSeconds = null;
            _state.SliceEndSeconds = null;
            RenderState();
            SliceCleared?.Invoke(this, EventArgs.Empty);
        };

        _mediaTimer.Interval = 200;
        _mediaTimer.Tick += (_, _) =>
        {
            if (_state.MediaReady && !_state.UserScrubbing && !_state.IsProcessing && !_state.IsLoadingMedia)
            {
                PlayerPositionPollRequested?.Invoke(this, EventArgs.Empty);
            }
        };

        KeyDown += HandleMainKeyDown;
        DragEnter += HandleDragEnter;
        DragDrop += HandleDragDrop;
    }

    private void HandleLanguageSelectionChanged(object? sender, EventArgs args)
    {
        if (_isRendering || _languageCombo.SelectedIndex < 0)
        {
            return;
        }

        _settings.Language = _languageCombo.SelectedIndex == 1 ? "en" : "ru";
        _state.StatusTextOverride = null;
        _state.StatusResourceKey = GetIdleStatusKey();
        _state.PlayerStateTextOverride = null;
        _state.PlayerStateResourceKey = _state.MediaReady
            ? "Main.Player.Ready"
            : _state.IsLoadingMedia
                ? "Main.Player.Loading"
                : _state.TargetMode == TargetMode.File
                    ? "Main.Player.Unavailable"
                    : "Main.Player.SelectFile";
        _settings.Save();

        if (!string.Equals(Localizer.LanguageCode, _settings.Language, StringComparison.OrdinalIgnoreCase))
        {
            Localizer.SetLanguage(_settings.Language);
        }
        else
        {
            ApplyStaticLanguage();
            RenderState();
        }
    }

    private void HandleLanguageChanged(object? sender, EventArgs args)
    {
        ApplyStaticLanguage();
        RenderState();
    }

    private void SelectFolder()
    {
        using (var dialog = new FolderBrowserDialog())
        {
            if (dialog.ShowDialog(this) != DialogResult.OK)
            {
                return;
            }

            SetTarget(dialog.SelectedPath, TargetMode.Folder);
            TargetSelected?.Invoke(this, new TargetPathEventArgs(dialog.SelectedPath, TargetMode.Folder));
        }
    }

    internal void OpenFromShell(string path)
    {
        if (!Path.IsPathRooted(path) || !File.Exists(path)) { SetStatusText(Localizer.LanguageCode=="en"?"File unavailable":"Файл недоступен"); return; }
        SetTarget(path, TargetMode.File);
        TargetSelected?.Invoke(this, new TargetPathEventArgs(path, TargetMode.File));
    }
    private void SelectFile()
    {
        using (var dialog = new OpenFileDialog())
        {
            dialog.Filter = Localizer.Get("Dialog.VideoFilter");
            if (dialog.ShowDialog(this) != DialogResult.OK)
            {
                return;
            }

            SetTarget(dialog.FileName, TargetMode.File);
            TargetSelected?.Invoke(this, new TargetPathEventArgs(dialog.FileName, TargetMode.File));
        }
    }

    private void SelectExternalCover()
    {
        using (var dialog = new OpenFileDialog())
        {
            dialog.Filter = Localizer.Get("Dialog.ImageFilter");
            if (dialog.ShowDialog(this) != DialogResult.OK)
            {
                return;
            }

            _state.ExternalCoverPath = dialog.FileName;
            RenderState();
            ExternalCoverChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private void HandleDragEnter(object? sender, DragEventArgs args)
    {
        args.Effect = args.Data != null && args.Data.GetDataPresent(DataFormats.FileDrop)
            ? DragDropEffects.Copy
            : DragDropEffects.None;
    }

    private void HandleDragDrop(object? sender, DragEventArgs args)
    {
        var dropped = args.Data?.GetData(DataFormats.FileDrop) as string[];
        if (dropped == null || dropped.Length == 0)
        {
            return;
        }

        var first = dropped[0];
        if (Directory.Exists(first))
        {
            SetTarget(first, TargetMode.Folder);
            TargetSelected?.Invoke(this, new TargetPathEventArgs(first, TargetMode.Folder));
        }
        else if (File.Exists(first))
        {
            SetTarget(first, TargetMode.File);
            TargetSelected?.Invoke(this, new TargetPathEventArgs(first, TargetMode.File));
        }
    }

    private void HandleMainKeyDown(object? sender, KeyEventArgs args)
    {
        if (_state.MediaReady && !_state.IsProcessing && !_state.IsSelectingFrame)
        {
            if (args.Control && args.KeyCode == Keys.Enter)
            {
                _chooseFrameButton.PerformClick();
                ConsumeKey(args);
                return;
            }

            if (args.Shift && args.KeyCode == Keys.Left)
            {
                RaiseSeekBy(-GetCoarseStepSeconds());
                ConsumeKey(args);
                return;
            }

            if (args.Shift && args.KeyCode == Keys.Right)
            {
                RaiseSeekBy(GetCoarseStepSeconds());
                ConsumeKey(args);
                return;
            }

            if (args.KeyCode == Keys.Left)
            {
                _previousFrameButton.PerformClick();
                ConsumeKey(args);
                return;
            }

            if (args.KeyCode == Keys.Right)
            {
                _nextFrameButton.PerformClick();
                ConsumeKey(args);
                return;
            }

            if (args.KeyCode == Keys.Space)
            {
                _playButton.PerformClick();
                ConsumeKey(args);
                return;
            }
        }

        if (args.KeyCode == Keys.Escape && _cancelButton.Enabled)
        {
            _cancelButton.PerformClick();
            ConsumeKey(args);
        }
    }

    private static void ConsumeKey(KeyEventArgs args)
    {
        args.Handled = true;
        args.SuppressKeyPress = true;
    }

    private void RaiseSeekBy(double deltaSeconds)
    {
        var target = Math.Max(0D, Math.Min(
            Math.Max(0D, _state.PlayerDurationSeconds - 0.001D),
            _state.PlayerPositionSeconds + deltaSeconds));
        PlayerSeekRequested?.Invoke(this, new PlayerSeekEventArgs(target, exact: true));
    }

    private void RaiseSeekRequested(bool exact)
    {
        if (!_state.MediaReady || _state.PlayerDurationSeconds <= 0D)
        {
            return;
        }

        var seconds = _state.PlayerDurationSeconds * (_seekBar.Value / 10000D);
        PlayerSeekRequested?.Invoke(this, new PlayerSeekEventArgs(seconds, exact));
    }

    private double GetCoarseStepSeconds()
    {
        if (_state.PlayerDurationSeconds <= 600D)
        {
            return 5D;
        }

        return _state.PlayerDurationSeconds <= 3600D ? 10D : 30D;
    }

    internal void SetTarget(string path, TargetMode mode)
    {
        _state.TargetPath = path ?? string.Empty;
        _state.TargetMode = mode;
        _state.IsLoadingMedia = false;
        _state.MediaReady = false;
        _state.MediaPlaying = false;
        _state.PlayerDurationSeconds = 0D;
        _state.PlayerPositionSeconds = 0D;
        _state.SelectedFrameSeconds = null;
        _state.SliceStartSeconds = null;
        _state.SliceEndSeconds = null;
        _state.StatusTextOverride = null;
        _state.PlayerStateTextOverride = null;
        _mediaTimer.Stop();

        if (mode == TargetMode.Folder)
        {
            _state.StatusResourceKey = "Main.Status.FolderSelected";
            _state.PlayerStateResourceKey = "Main.Player.SelectFile";
        }
        else if (mode == TargetMode.File)
        {
            _state.StatusResourceKey = "Main.Status.FileSelected";
            _state.PlayerStateResourceKey = "Main.Player.SelectFile";
        }
        else
        {
            _state.StatusResourceKey = "Main.Status.Waiting";
            _state.PlayerStateResourceKey = "Main.Player.SelectFile";
        }

        ReplaceSelectedImage(null);
        _state.ProgressCurrent = 0;
        _state.ProgressTotal = 0;
        RenderState();
    }

    internal void SetMediaLoading(bool loading)
    {
        _state.IsLoadingMedia = loading;
        _state.MediaReady = loading ? false : _state.MediaReady;
        _state.StatusTextOverride = null;
        _state.PlayerStateTextOverride = null;
        if (loading)
        {
            _mediaTimer.Stop();
            _state.StatusResourceKey = "Main.Status.MediaLoading";
            _state.PlayerStateResourceKey = "Main.Player.Loading";
        }
        RenderState();
    }

    internal void SetMediaReady(bool ready, double durationSeconds = 0D)
    {
        _state.IsLoadingMedia = false;
        _state.MediaReady = ready;
        _state.MediaPlaying = false;
        _state.PlayerDurationSeconds = Math.Max(0D, durationSeconds);
        _state.PlayerPositionSeconds = 0D;
        _state.StatusTextOverride = null;
        _state.PlayerStateTextOverride = null;
        _state.StatusResourceKey = ready ? "Main.Status.MediaReady" : "Main.Status.PreviewUnavailable";
        _state.PlayerStateResourceKey = ready ? "Main.Player.Ready" : "Main.Player.Unavailable";
        if (ready)
        {
            _mediaTimer.Start();
        }
        else
        {
            _mediaTimer.Stop();
        }
        RenderState();
    }

    internal void SetMediaPlaying(bool playing)
    {
        _state.MediaPlaying = playing && _state.MediaReady;
        RenderPlaybackState();
    }

    internal void UpdatePlayerPosition(double currentSeconds, double? durationSeconds = null)
    {
        var previousDuration = _state.PlayerDurationSeconds;
        if (durationSeconds.HasValue)
        {
            _state.PlayerDurationSeconds = Math.Max(0D, durationSeconds.Value);
        }

        _state.PlayerPositionSeconds = Math.Max(0D, Math.Min(
            Math.Max(0D, _state.PlayerDurationSeconds),
            currentSeconds));
        RenderPlaybackClock();
        if (Math.Abs(previousDuration - _state.PlayerDurationSeconds) > 0.0001D)
        {
            RenderCoarseStep();
        }
    }

    internal void SetSelectingFrame(bool selecting)
    {
        _state.IsSelectingFrame = selecting;
        _state.StatusTextOverride = null;
        if (selecting)
        {
            _state.StatusResourceKey = "Main.Status.SelectingFrame";
        }
        RenderState();
    }

    internal void SetSelectedFrame(double seconds, Image preview)
    {
        if (preview == null)
        {
            throw new ArgumentNullException(nameof(preview));
        }

        _state.IsSelectingFrame = false;
        _state.SelectedFrameSeconds = Math.Max(0D, seconds);
        _state.StatusTextOverride = null;
        _state.StatusResourceKey = "Main.Status.FrameSelected";
        ReplaceSelectedImage(new Bitmap(preview));
        RenderState();
    }

    internal void ClearSelectedFrame()
    {
        _state.SelectedFrameSeconds = null;
        _state.StatusTextOverride = null;
        _state.StatusResourceKey = GetIdleStatusKey();
        ReplaceSelectedImage(null);
        RenderState();
    }

    internal void SetTranscodeCapability(bool available)
    {
        _state.CanTranscode = available;
        _isRendering = true;
        try
        {
            _transcodeCheckBox.Checked = available && _settings.AllowTranscode;
            if (!available && _exactSliceRadio.Checked)
            {
                _fastSliceRadio.Checked = true;
            }
        }
        finally
        {
            _isRendering = false;
        }
        RenderState();
    }

    internal void SetProcessing(bool processing, bool preserveStatus = false)
    {
        _state.IsProcessing = processing;
        if (processing || !preserveStatus)
        {
            _state.StatusTextOverride = null;
            _state.StatusResourceKey = processing ? "Main.Status.Processing" : GetIdleStatusKey();
        }
        if (processing)
        {
            _state.MediaPlaying = false;
            _mediaTimer.Stop();
        }
        else if (_state.MediaReady)
        {
            _mediaTimer.Start();
        }
        RenderState();
    }

    internal void SetCancelling()
    {
        _state.StatusTextOverride = null;
        _state.StatusResourceKey = "Main.Status.Cancelling";
        RenderStatus();
    }

    internal void SetStatusResource(string resourceKey, params object[] arguments)
    {
        _state.StatusResourceKey = resourceKey;
        _state.StatusArguments = arguments ?? new object[0];
        _state.StatusTextOverride = null;
        RenderStatus();
    }

    internal void SetStatusText(string text)
    {
        _state.StatusTextOverride = text ?? string.Empty;
        RenderStatus();
    }

    internal void SetPlayerStateResource(string resourceKey, params object[] arguments)
    {
        _state.PlayerStateResourceKey = resourceKey;
        _state.PlayerStateArguments = arguments ?? new object[0];
        _state.PlayerStateTextOverride = null;
        RenderPlayerState();
    }

    internal void SetPlayerStateText(string text)
    {
        _state.PlayerStateTextOverride = text ?? string.Empty;
        RenderPlayerState();
    }

    internal void SetProgress(int current, int total)
    {
        _state.ProgressTotal = Math.Max(0, total);
        _state.ProgressCurrent = _state.ProgressTotal == 0
            ? 0
            : Math.Max(0, Math.Min(current, _state.ProgressTotal));
        RenderProgress();
    }

    internal void SetProgressAndStatus(int current, int total, string status)
    {
        _state.ProgressTotal = Math.Max(0, total);
        _state.ProgressCurrent = _state.ProgressTotal == 0
            ? 0
            : Math.Max(0, Math.Min(current, _state.ProgressTotal));
        _state.StatusTextOverride = status ?? string.Empty;

        RenderProgress();
        RenderStatus();
    }

    internal void AppendLog(string line)
    {
        if (IsDisposed || Disposing)
        {
            return;
        }

        if (InvokeRequired)
        {
            BeginInvoke(new Action<string>(AppendLog), line);
            return;
        }

        _logTextBox.AppendText((line ?? string.Empty) + Environment.NewLine);
        _logTextBox.SelectionStart = _logTextBox.TextLength;
        _logTextBox.ScrollToCaret();
    }

    internal void ClearLog()
    {
        if (IsDisposed || Disposing)
        {
            return;
        }

        if (InvokeRequired)
        {
            BeginInvoke(new Action(ClearLog));
            return;
        }
        _logTextBox.Clear();
    }

    internal void SetSlicePoints(double? startSeconds, double? endSeconds)
    {
        _state.SliceStartSeconds = startSeconds;
        _state.SliceEndSeconds = endSeconds;
        RenderState();
    }

    private string GetIdleStatusKey()
    {
        if (_state.TargetMode == TargetMode.Folder)
        {
            return "Main.Status.FolderSelected";
        }

        if (_state.TargetMode == TargetMode.File && _state.MediaReady)
        {
            return "Main.Status.MediaReady";
        }

        return _state.TargetMode == TargetMode.File
            ? "Main.Status.FileSelected"
            : "Main.Status.Waiting";
    }

    private void RenderState()
    {
        if (IsDisposed)
        {
            return;
        }

#if DEBUG
        FullRenderPassCountForDiagnostics++;
#endif

        _isRendering = true;
        try
        {
            _targetTextBox.Text = _state.TargetPath;
            _folderPercentValueLabel.Text = string.Format(CultureInfo.InvariantCulture, "{0} %", _folderPercentTrack.Value);

            _externalCoverLabel.Text = _state.HasExternalCover
                ? Localizer.Format("Main.Cover.File", Path.GetFileName(_state.ExternalCoverPath))
                : Localizer.Get("Main.Cover.VideoFrame");

            RenderStatus();
            RenderProgress();
            RenderPlayerText();

            var processing = _state.IsProcessing;
            var playerEnabled = _state.TargetMode == TargetMode.File && !processing;
            var mediaControlsEnabled = playerEnabled && _state.MediaReady;

            _folderButton.Enabled = !processing;
            _fileButton.Enabled = !processing;
            _folderModeGroup.Enabled = _state.TargetMode == TargetMode.Folder && !processing;
            _compatibilityGroup.Enabled = !processing;
            _playerGroup.Enabled = playerEnabled;
            _aboutButton.Enabled = !processing;
            _languageCombo.Enabled = !processing && !_state.IsLoadingMedia && !_state.IsSelectingFrame;

            _transcodeCheckBox.Enabled = _state.CanTranscode && !processing;
            _clearExternalCoverButton.Enabled = _state.HasExternalCover && !processing;
            _exactSliceRadio.Enabled = _state.CanTranscode && !processing;

            _playButton.Enabled = mediaControlsEnabled;
            _seekBar.Enabled = mediaControlsEnabled;
            _previousFrameButton.Enabled = mediaControlsEnabled;
            _nextFrameButton.Enabled = mediaControlsEnabled;
            _chooseFrameButton.Enabled = mediaControlsEnabled && !_state.IsSelectingFrame;
            _soundCheckBox.Enabled = mediaControlsEnabled;

            _startButton.Enabled = !processing && !_state.IsLoadingMedia &&
                (_state.TargetMode == TargetMode.Folder ||
                 (_state.TargetMode == TargetMode.File && (_state.HasSelectedFrame || _state.HasExternalCover)));
            _cancelButton.Enabled = processing;

            var desiredLanguageIndex = string.Equals(Localizer.LanguageCode, "en", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
            if (_languageCombo.SelectedIndex != desiredLanguageIndex)
            {
                _languageCombo.SelectedIndex = desiredLanguageIndex;
            }
        }
        finally
        {
            _isRendering = false;
        }
    }

    private void ApplyStaticLanguage()
    {
        Text = $"{AppMetadata.ProductName} {AppMetadata.Version}";
        _targetLabel.Text = Localizer.Get("Main.SelectTarget");
        _languageLabel.Text = Localizer.Get("Main.Language");
        _folderButton.Text = Localizer.Get("Main.Folder");
        _fileButton.Text = Localizer.Get("Main.File");

        _folderModeGroup.Text = Localizer.Get("Main.FolderMode.Title");
        _folderPercentLabel.Text = Localizer.Get("Main.FolderMode.Percent");

        _compatibilityGroup.Text = Localizer.Get("Main.Compatibility.Title");
        _transcodeCheckBox.Text = Localizer.Get("Main.Transcode");
        _externalCoverButton.Text = Localizer.Get("Main.ExternalCover");
        _clearExternalCoverButton.Text = Localizer.Get("Main.Clear");

        _startButton.Text = Localizer.LanguageCode=="en"?"START • SAVE COPY":"СТАРТ • СОХРАНИТЬ КОПИЮ";
        _cancelButton.Text = Localizer.Get("Main.Cancel");
        _aboutButton.Text = Localizer.Get("Main.About");
        _logLabel.Text = Localizer.Get("Main.Log");

        _playerGroup.Text = Localizer.Get("Main.Player.Title");
        _soundCheckBox.Text = Localizer.Get("Main.Sound");
        _previousFrameButton.Text = Localizer.Get("Main.PreviousFrame");
        _nextFrameButton.Text = Localizer.Get("Main.NextFrame");
        _chooseFrameButton.Text = Localizer.Get("Main.ChooseFrame");

        _sliceGroup.Text = Localizer.Get("Main.Slice.Title");
        _sliceStartButton.Text = Localizer.Get("Main.Slice.SetStart");
        _sliceEndButton.Text = Localizer.Get("Main.Slice.SetEnd");
        _fastSliceRadio.Text = Localizer.Get("Main.Slice.Fast");
        _exactSliceRadio.Text = Localizer.Get("Main.Slice.Exact");
        _clearSliceButton.Text = Localizer.Get("Main.Slice.Clear");
        _hintLabel.Text = Localizer.Get("Main.Hint");
    }

    private void RenderProgress()
    {
        string text;
        int width;
        if (_state.ProgressTotal <= 0)
        {
            text = Localizer.Get("Main.Progress.Waiting");
            width = 0;
        }
        else
        {
            var ratio = (double)_state.ProgressCurrent / _state.ProgressTotal;
            var percent = (int)Math.Round(ratio * 100D);
            text = Localizer.Format(
                "Main.Progress.Value",
                _state.ProgressCurrent,
                _state.ProgressTotal,
                percent);
            width = (int)Math.Round(_progressTrackPanel.ClientSize.Width * ratio);
        }

        if (!string.Equals(_progressInfoLabel.Text, text, StringComparison.Ordinal))
        {
            _progressInfoLabel.Text = text;
        }
        if (_progressFillPanel.Width != width)
        {
            _progressFillPanel.Width = width;
        }
    }

    private void RenderPlayerText()
    {
        RenderPlaybackState();
        RenderPlaybackClock();
        RenderCoarseStep();
        RenderPlayerState();

        if (_state.HasSelectedFrame)
        {
            _selectedTimeLabel.Text = Localizer.Format(
                "Main.Selected.Value",
                FormatTime(_state.SelectedFrameSeconds!.Value, milliseconds: true));
            _selectedInfoLabel.Text = Localizer.Get("Main.Selected.Verified");
        }
        else
        {
            _selectedTimeLabel.Text = Localizer.Get("Main.Selected.None");
            _selectedInfoLabel.Text = Localizer.Get("Main.Selected.Instruction");
        }

        _sliceStartLabel.Text = _state.SliceStartSeconds.HasValue
            ? FormatTime(_state.SliceStartSeconds.Value, milliseconds: true)
            : "--:--:--.---";
        _sliceEndLabel.Text = _state.SliceEndSeconds.HasValue
            ? FormatTime(_state.SliceEndSeconds.Value, milliseconds: true)
            : "--:--:--.---";

    }

    private void RenderStatus()
    {
        var text = _state.StatusTextOverride
            ?? FormatResource(_state.StatusResourceKey, _state.StatusArguments);
        if (!string.Equals(_statusLabel.Text, text, StringComparison.Ordinal))
        {
            _statusLabel.Text = text;
        }
    }

    private void RenderPlaybackState()
    {
        var text = _state.MediaPlaying ? "❚❚" : "▶";
        if (!string.Equals(_playButton.Text, text, StringComparison.Ordinal))
        {
            _playButton.Text = text;
        }
    }

    private void RenderPlaybackClock()
    {
        var timeText = string.Format(
            CultureInfo.InvariantCulture,
            "{0} / {1}",
            FormatTime(_state.PlayerPositionSeconds, milliseconds: true),
            FormatTime(_state.PlayerDurationSeconds, milliseconds: false));
        if (!string.Equals(_playerTimeLabel.Text, timeText, StringComparison.Ordinal))
        {
            _playerTimeLabel.Text = timeText;
        }

        if (_state.UserScrubbing)
        {
            return;
        }

        var value = 0;
        if (_state.PlayerDurationSeconds > 0D)
        {
            value = (int)Math.Round((_state.PlayerPositionSeconds / _state.PlayerDurationSeconds) * 10000D);
            value = Math.Max(_seekBar.Minimum, Math.Min(_seekBar.Maximum, value));
        }

        if (_seekBar.Value != value)
        {
            _seekBar.Value = value;
        }
    }

    private void RenderCoarseStep()
    {
        var text = _state.MediaReady
            ? Localizer.Format("Main.Player.CoarseStep", GetCoarseStepSeconds())
            : Localizer.Get("Main.Player.CoarseStepNone");
        if (!string.Equals(_coarseStepLabel.Text, text, StringComparison.Ordinal))
        {
            _coarseStepLabel.Text = text;
        }
    }

    private void RenderPlayerState()
    {
        var text = _state.PlayerStateTextOverride
            ?? FormatResource(_state.PlayerStateResourceKey, _state.PlayerStateArguments);
        if (!string.Equals(_playerStateLabel.Text, text, StringComparison.Ordinal))
        {
            _playerStateLabel.Text = text;
        }

        var color = _state.MediaReady
            ? Color.DarkGreen
            : (string.Equals(_state.PlayerStateResourceKey, "Main.Player.Unavailable", StringComparison.Ordinal)
                ? Color.Firebrick
                : Color.Gray);
        if (_playerStateLabel.ForeColor != color)
        {
            _playerStateLabel.ForeColor = color;
        }
    }

    private static string FormatResource(string key, object[] arguments)
    {
        return arguments.Length == 0 ? Localizer.Get(key) : Localizer.Format(key, arguments);
    }

    private static string FormatTime(double seconds, bool milliseconds)
    {
        if (double.IsNaN(seconds) || double.IsInfinity(seconds) || seconds < 0D)
        {
            seconds = 0D;
        }

        var hours = (int)Math.Floor(seconds / 3600D);
        var minutes = (int)Math.Floor((seconds % 3600D) / 60D);
        var secondsWhole = (int)Math.Floor(seconds % 60D);
        if (!milliseconds)
        {
            return string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}:{2:00}", hours, minutes, secondsWhole);
        }

        var millis = (int)Math.Floor((seconds - Math.Floor(seconds)) * 1000D);
        return string.Format(
            CultureInfo.InvariantCulture,
            "{0:00}:{1:00}:{2:00}.{3:000}",
            hours,
            minutes,
            secondsWhole,
            millis);
    }

    private void ReplaceSelectedImage(Image? next)
    {
        var old = _selectedPictureBox.Image;
        _selectedPictureBox.Image = next;
        old?.Dispose();
    }

    private void HandleFormClosed(object? sender, FormClosedEventArgs args)
    {
        _settings.FolderFramePercent = _folderPercentTrack.Value;
        if (_state.CanTranscode)
        {
            _settings.AllowTranscode = _transcodeCheckBox.Checked;
        }
        if(preferencesChanged) _settings.Save();
    }

    protected override void Dispose(bool disposing)
    {
        if (!disposing || _resourcesDisposed)
        {
            base.Dispose(disposing);
            return;
        }

        _resourcesDisposed = true;
        Localizer.LanguageChanged -= HandleLanguageChanged;
        _mediaTimer.Stop();
        _mediaTimer.Dispose();
        ReplaceSelectedImage(null);

        base.Dispose(true);

        _percentFont.Dispose();
        _startFont.Dispose();
        _logFont.Dispose();
        _timeFont.Dispose();
        _selectedTimeFont.Dispose();
        _ownedIcon?.Dispose();
        _ownedIcon = null;
    }
}
