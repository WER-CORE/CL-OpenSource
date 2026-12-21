using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using CL.Core.Services;
using CL_CLegendary_Launcher_.Avalonia.Input.Gamepad;
using CL_CLegendary_Launcher_.Avalonia.Services;

namespace CL_CLegendary_Launcher_.Avalonia.Views.Dialogs;

public partial class GamepadKeyboardDialog : Window, IGamepadActionInterceptor
{
    private static bool _isOpen;

    private readonly TextBox _targetTextBox;
    private readonly GamepadKeyboardState _state;
    private readonly List<List<Button>> _rowButtons = new();
    private readonly GamepadInputService? _gamepadService;
    private GamepadGlyphStyle _glyphStyle = GamepadGlyphStyle.Xbox;

    public GamepadKeyboardDialog()
    {
        InitializeComponent();
        _targetTextBox = new TextBox();
        _state = new GamepadKeyboardState();
    }

    public GamepadKeyboardDialog(TextBox targetTextBox)
    {
        InitializeComponent();
        this.EnableAutoMemoryCleanup();
        _targetTextBox = targetTextBox;
        _state = new GamepadKeyboardState(targetTextBox.Text);
        Title = LocalizationManager.GetString("GamepadKeyboard.Title", "Екранна клавіатура");

        _gamepadService = (Application.Current as App)?.ServiceProvider?.GetService(typeof(GamepadInputService)) as GamepadInputService;
        if (_gamepadService != null)
        {
            _glyphStyle = _gamepadService.CurrentGlyphStyle;
            _gamepadService.GlyphStyleChanged += OnGlyphStyleChanged;
            _gamepadService.GamepadConnected += OnGamepadDeviceChanged;
            _gamepadService.GamepadDisconnected += OnGamepadDeviceChanged;
        }

        Closed += OnDialogClosed;
        RebuildKeys();
        UpdatePreview();
        UpdateGlyphHints();
    }

    public string ResultText => _state.Text;
    public bool SubmittedWithConfirm { get; private set; }

    public static async void OpenForTextBox(TextBox targetTextBox)
    {
        if (_isOpen || targetTextBox.IsReadOnly || !targetTextBox.IsEnabled)
        {
            return;
        }

        if (TopLevel.GetTopLevel(targetTextBox) is not Window owner || !owner.IsVisible)
        {
            return;
        }

        _isOpen = true;
        var dialog = new GamepadKeyboardDialog(targetTextBox);
        try
        {
            await dialog.ShowDialog(owner);
        }
        finally
        {
            _isOpen = false;
        }

        targetTextBox.Text = dialog.ResultText;
        targetTextBox.CaretIndex = dialog.ResultText.Length;

        if (dialog.SubmittedWithConfirm && targetTextBox.KeyBindings.Count > 0)
        {
            targetTextBox.RaiseEvent(new KeyEventArgs
            {
                RoutedEvent = InputElement.KeyDownEvent,
                Source = targetTextBox,
                Key = Key.Enter
            });
        }

        Dispatcher.UIThread.Post(() =>
        {
            if (owner.IsVisible)
            {
                owner.Activate();
                owner.FocusManager?.Focus(targetTextBox, NavigationMethod.Directional, KeyModifiers.None);
            }
        }, DispatcherPriority.Loaded);
    }

    public bool HandleGamepadAction(UiNavAction action)
    {
        switch (action)
        {
            case UiNavAction.Up:
                _state.Move(NavAxisDirection.Up);
                UpdateSelectionVisuals();
                return true;

            case UiNavAction.Down:
                _state.Move(NavAxisDirection.Down);
                UpdateSelectionVisuals();
                return true;

            case UiNavAction.Left:
                _state.Move(NavAxisDirection.Left);
                UpdateSelectionVisuals();
                return true;

            case UiNavAction.Right:
                _state.Move(NavAxisDirection.Right);
                UpdateSelectionVisuals();
                return true;

            case UiNavAction.Confirm:
                AvaloniaSoundService.Click();
                if (_state.ActivateFocusedKey(out bool shouldComplete))
                {
                    SyncTextToTarget();
                    if (shouldComplete)
                    {
                        SubmittedWithConfirm = true;
                        Close();
                    }
                    else
                    {
                        RebuildKeys();
                    }
                }
                return true;

            case UiNavAction.Secondary:
                AvaloniaSoundService.Click();
                _state.Backspace();
                SyncTextToTarget();
                return true;

            case UiNavAction.Tertiary:
                AvaloniaSoundService.Click();
                _state.InsertSpace();
                SyncTextToTarget();
                return true;

            case UiNavAction.TabPrev:
                AvaloniaSoundService.Click();
                _state.PrevLayout();
                RebuildKeys();
                return true;

            case UiNavAction.TabNext:
                AvaloniaSoundService.Click();
                _state.NextLayout();
                RebuildKeys();
                return true;

            case UiNavAction.Submit:
                AvaloniaSoundService.Click();
                SyncTextToTarget();
                SubmittedWithConfirm = true;
                Close();
                return true;

            case UiNavAction.Back:
                AvaloniaSoundService.Click();
                SyncTextToTarget();
                Close();
                return true;

            default:
                return true;
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            SyncTextToTarget();
            Close();
        }
        else if (e.Key == Key.Enter)
        {
            e.Handled = true;
            SyncTextToTarget();
            SubmittedWithConfirm = true;
            Close();
        }
    }

    private void RebuildKeys()
    {
        RowsHost.Children.Clear();
        _rowButtons.Clear();

        var rows = _state.GetRows();
        LayoutBadgeText.Text = _state.LayoutDisplayName;

        for (int r = 0; r < rows.Count; r++)
        {
            var rowDefs = rows[r];
            var rowGrid = new Grid();
            var buttons = new List<Button>(rowDefs.Count);

            int colIndex = 0;
            for (int c = 0; c < rowDefs.Count; c++)
            {
                GamepadKeyDef keyDef = rowDefs[c];
                int span = Math.Max(1, keyDef.ColumnSpan);
                for (int s = 0; s < span; s++)
                {
                    rowGrid.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star));
                }

                int capturedRow = r;
                int capturedCol = c;
                GamepadKeyDef capturedKey = keyDef;

                var btn = new Button
                {
                    Content = ResolveKeyLabel(keyDef)
                };
                btn.Classes.Add("vk-key");

                if (keyDef.Kind == GamepadKeyKind.Done ||
                    (keyDef.Kind == GamepadKeyKind.Shift && _state.IsShifted))
                {
                    btn.Classes.Add("vk-accent");
                }

                btn.Click += (_, _) =>
                {
                    AvaloniaSoundService.Click();
                    _state.SetFocus(capturedRow, capturedCol);
                    if (_state.ActivateKey(capturedKey, out bool shouldComplete))
                    {
                        SyncTextToTarget();
                        if (shouldComplete)
                        {
                            SubmittedWithConfirm = true;
                            Close();
                        }
                        else
                        {
                            RebuildKeys();
                        }
                    }
                };

                Grid.SetColumn(btn, colIndex);
                Grid.SetColumnSpan(btn, span);
                rowGrid.Children.Add(btn);
                buttons.Add(btn);
                colIndex += span;
            }

            _rowButtons.Add(buttons);
            RowsHost.Children.Add(rowGrid);
        }

        UpdateSelectionVisuals();
    }

    private void UpdateSelectionVisuals()
    {
        for (int r = 0; r < _rowButtons.Count; r++)
        {
            var row = _rowButtons[r];
            for (int c = 0; c < row.Count; c++)
            {
                bool selected = r == _state.FocusedRow && c == _state.FocusedColumn;
                row[c].Classes.Set("vk-selected", selected);
            }
        }
    }

    private void SyncTextToTarget()
    {
        _targetTextBox.Text = _state.Text;
        _targetTextBox.CaretIndex = _state.Text.Length;
        UpdatePreview();
    }

    private void UpdatePreview()
    {
        string display = string.IsNullOrEmpty(_state.Text) ? "|" : $"{_state.Text}|";
        PreviewTextBlock.Text = display;
    }

    private string ResolveKeyLabel(GamepadKeyDef keyDef) => keyDef.Kind switch
    {
        GamepadKeyKind.Clear => LocalizationManager.GetString("GamepadKeyboard.Clear", "Очистити"),
        GamepadKeyKind.Space => LocalizationManager.GetString("GamepadKeyboard.Space", "Пробіл"),
        GamepadKeyKind.Done => LocalizationManager.GetString("GamepadKeyboard.Done", "Готово"),
        GamepadKeyKind.Shift => _state.IsShifted
            ? LocalizationManager.GetString("GamepadKeyboard.Shift", "Shift").ToUpperInvariant()
            : LocalizationManager.GetString("GamepadKeyboard.Shift", "Shift"),
        _ => keyDef.Label
    };

    private void OnGlyphStyleChanged(GamepadGlyphStyle style)
    {
        Dispatcher.UIThread.Post(() =>
        {
            _glyphStyle = style;
            UpdateGlyphHints();
        });
    }

    private void OnGamepadDeviceChanged(GamepadDeviceInfo _)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_gamepadService != null)
            {
                _glyphStyle = _gamepadService.CurrentGlyphStyle;
            }
            UpdateGlyphHints();
        });
    }

    private void OnDialogClosed(object? sender, EventArgs e)
    {
        if (_gamepadService != null)
        {
            _gamepadService.GlyphStyleChanged -= OnGlyphStyleChanged;
            _gamepadService.GamepadConnected -= OnGamepadDeviceChanged;
            _gamepadService.GamepadDisconnected -= OnGamepadDeviceChanged;
        }
    }

    private void UpdateGlyphHints()
    {
        GamepadDeviceInfo? device = _gamepadService?.ActiveDevice;
        bool isUnknown = device?.IsUnknownGamepad ?? false;
        GamepadProfile? profile = device != null
            ? _gamepadService?.MappingConfig.FindProfile(device.Guid, device.Name)
            : null;

        string confirmGlyph = GamepadGlyphMapper.ResolveActionGlyph(UiNavAction.Confirm, profile, isUnknown, _glyphStyle);
        string eraseGlyph = GamepadGlyphMapper.ResolveActionGlyph(UiNavAction.Secondary, profile, isUnknown, _glyphStyle);
        string spaceGlyph = GamepadGlyphMapper.ResolveActionGlyph(UiNavAction.Tertiary, profile, isUnknown, _glyphStyle);
        string tabPrevGlyph = GamepadGlyphMapper.ResolveActionGlyph(UiNavAction.TabPrev, profile, isUnknown, _glyphStyle);
        string tabNextGlyph = GamepadGlyphMapper.ResolveActionGlyph(UiNavAction.TabNext, profile, isUnknown, _glyphStyle);
        string submitGlyph = GamepadGlyphMapper.ResolveActionGlyph(UiNavAction.Submit, profile, isUnknown, _glyphStyle);
        string backGlyph = GamepadGlyphMapper.ResolveActionGlyph(UiNavAction.Back, profile, isUnknown, _glyphStyle);

        HintConfirmText.Text = $"{confirmGlyph} — {LocalizationManager.GetString("GamepadKeyboard.HintInput", "Ввести")}";
        HintBackspaceText.Text = $"{eraseGlyph} — {LocalizationManager.GetString("GamepadKeyboard.HintErase", "Стерти")}";
        HintSpaceText.Text = $"{spaceGlyph} — {LocalizationManager.GetString("GamepadKeyboard.HintSpace", "Пробіл")}";
        HintLayoutText.Text = $"{tabPrevGlyph}/{tabNextGlyph} — {LocalizationManager.GetString("GamepadKeyboard.HintLayout", "Розкладка")}";
        HintSubmitText.Text = $"{submitGlyph} — {LocalizationManager.GetString("GamepadKeyboard.HintDone", "Готово")}";
        HintCloseText.Text = $"{backGlyph} — {LocalizationManager.GetString("GamepadKeyboard.HintClose", "Закрити")}";
    }

    private void Header_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            BeginMoveDrag(e);
        }
    }
}
