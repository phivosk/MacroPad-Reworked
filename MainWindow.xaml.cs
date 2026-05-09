using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using RSoft.MacroPad.BLL.Infrasturture;
using RSoft.MacroPad.BLL.Infrasturture.Configuration;
using RSoft.MacroPad.BLL.Infrasturture.Model;
using RSoft.MacroPad.BLL.Infrasturture.Physical;
using RSoft.MacroPad.BLL.Infrasturture.Protocol.Mappers;
using RSoft.MacroPad.BLL.Infrasturture.UsbDevice;
using MouseButtonModel = RSoft.MacroPad.BLL.Infrasturture.Model.MouseButton;
using Report = RSoft.MacroPad.BLL.Infrasturture.Protocol.Report;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Drawing;
using WinForms = System.Windows.Forms;
using System.Text.RegularExpressions;
using WpfApplication = System.Windows.Application;
using WpfButton = System.Windows.Controls.Button;
using WpfBrush = System.Windows.Media.Brush;
using WpfBrushes = System.Windows.Media.Brushes;
using WpfMessageBox = System.Windows.MessageBox;
using WpfKeyEventArgs = System.Windows.Input.KeyEventArgs;
using WpfTextBox = System.Windows.Controls.TextBox;

namespace MacroPad_Reworked
{
    public partial class MainWindow : Window, INotifyPropertyChanged
    {
        
        private static readonly VirtualKey[] GhostKeysMap = new VirtualKey[]
        {
            VirtualKey.None,
            VirtualKey.A, VirtualKey.B, VirtualKey.C, VirtualKey.D, VirtualKey.E,
            VirtualKey.F, VirtualKey.G, VirtualKey.H, VirtualKey.I, VirtualKey.J,
            VirtualKey.K, VirtualKey.L, VirtualKey.M, VirtualKey.N, VirtualKey.O,
            VirtualKey.P, VirtualKey.Q, VirtualKey.R, VirtualKey.S, VirtualKey.T,
            VirtualKey.U, VirtualKey.V, VirtualKey.W, VirtualKey.X, VirtualKey.Y,
            VirtualKey.Z,
            VirtualKey.D1, VirtualKey.D2, VirtualKey.D3, VirtualKey.D4, VirtualKey.D5,
            VirtualKey.D6, VirtualKey.D7, VirtualKey.D8, VirtualKey.D9
        };

        
        private readonly LayoutParser _layoutParser = new LayoutParser();
        private readonly ConfigurationReader _configurationReader = new ConfigurationReader();
        private readonly ComposerRepository _composerRepository = new ComposerRepository();
        private readonly IUsb _usb = new HidLibUsb(); 
        private KeyboardHook? _hook;
        private DispatcherTimer _usbTimer;
        private readonly string _scriptsFilePath = Path.Combine(AppContext.BaseDirectory, "macros_pro.json");
        private WinForms.NotifyIcon _notifyIcon;
        private bool _isReallyClosing = false; 
        private bool _isFirstTimeHidden = true;

        
        public ObservableCollection<KeyboardLayout> Layouts { get; set; } = new ObservableCollection<KeyboardLayout>();
        public ObservableCollection<VisualKeyViewModel> VisualKeys { get; set; } = new ObservableCollection<VisualKeyViewModel>();
        public ObservableCollection<SequenceItemViewModel> RecordedSequence { get; set; } = new ObservableCollection<SequenceItemViewModel>();
        
        public IEnumerable<LedMode> LedModes => Enum.GetValues(typeof(LedMode)).Cast<LedMode>();
        public IEnumerable<LedColor> LedColors => Enum.GetValues(typeof(LedColor)).Cast<LedColor>();
        public IEnumerable<MediaKey> MediaKeys => Enum.GetValues(typeof(MediaKey)).Cast<MediaKey>();

        public IEnumerable<MouseButtonModel> MouseButtons => Enum.GetValues(typeof(MouseButtonModel)).Cast<MouseButtonModel>();

        
        public ICommand SelectKeyCommand { get; }
        public ICommand ClearMacroCommand { get; }
        public ICommand DeleteLastCommand { get; }
        public ICommand UploadCommand { get; }

        private KeyboardLayout? _selectedLayout;
        public KeyboardLayout? SelectedLayout
        {
            get => _selectedLayout;
            set { _selectedLayout = value; OnPropertyChanged(); BuildVisualizer(); }
        }

        private VisualKeyViewModel? _selectedKey;
        public VisualKeyViewModel? SelectedKey
        {
            get => _selectedKey;
            set 
            { 
                if (_selectedKey != null) _selectedKey.IsSelected = false;
                _selectedKey = value; 
                if (_selectedKey != null) _selectedKey.IsSelected = true;
                
                UpdateActionText();
                OnPropertyChanged(); 
                OnPropertyChanged(nameof(CanUpload)); 
                OnPropertyChanged(nameof(IsKnobSelected)); 
            }
        }

        
        public bool IsKnobSelected => SelectedKey != null && SelectedKey.IsKnob;
        
        private InputAction _activeAction = InputAction.None;
        private const int DuplicateThresholdMs = 300; 
        
        
        private string _selectedActionText = "Select a key on the left...";
        public string SelectedActionText { get => _selectedActionText; set { _selectedActionText = value; OnPropertyChanged(); } }

        
        private bool _isRecording;
        public bool IsRecording { get => _isRecording; set { _isRecording = value; OnPropertyChanged(); if (value) RecordedSequence.Clear(); } }

        private int _delay = 100;
        public int Delay { get => _delay; set { _delay = value; OnPropertyChanged(); } }

        private LedMode _selectedLedMode = LedMode.Mode1;
        public LedMode SelectedLedMode { get => _selectedLedMode; set { _selectedLedMode = value; OnPropertyChanged(); } }

        private LedColor _selectedLedColor = LedColor.Random;
        public LedColor SelectedLedColor { get => _selectedLedColor; set { _selectedLedColor = value; OnPropertyChanged(); } }

        private MediaKey _selectedMediaKey = MediaKey.PlayPause;
        public MediaKey SelectedMediaKey { get => _selectedMediaKey; set { _selectedMediaKey = value; OnPropertyChanged(); } }

        private MouseButtonModel _selectedMouseButton = MouseButtonModel.Left;
        public MouseButtonModel SelectedMouseButton { get => _selectedMouseButton; set { _selectedMouseButton = value; OnPropertyChanged(); } }

        private int _selectedTabIndex = 0;
        public int SelectedTabIndex { get => _selectedTabIndex; set { _selectedTabIndex = value; OnPropertyChanged(); } }

        
        private bool _isConnected;
        public bool IsConnected { get => _isConnected; set { _isConnected = value; OnPropertyChanged(); OnPropertyChanged(nameof(CanUpload)); } }
        private string _statusText = "Waiting for device...";
        public string StatusText { get => _statusText; set { _statusText = value; OnPropertyChanged(); } }
        private WpfBrush _statusColor = WpfBrushes.Gray;
        public WpfBrush StatusColor { get => _statusColor; set { _statusColor = value; OnPropertyChanged(); } }
        private string _statusIcon = "LanDisconnect";
        public string StatusIcon { get => _statusIcon; set { _statusIcon = value; OnPropertyChanged(); } }

        public bool CanUpload => IsConnected && _activeAction != InputAction.None;

        
        public Dictionary<InputAction, ObservableCollection<ScriptAction>> SavedScripts { get; set; } = new();

        private ObservableCollection<ScriptAction> _currentScriptActions = new();
        public ObservableCollection<ScriptAction> CurrentScriptActions
        {
            get => _currentScriptActions;
            set { _currentScriptActions = value; OnPropertyChanged(); }
        }

        public IEnumerable<ScriptActionType> ActionTypes => Enum.GetValues(typeof(ScriptActionType)).Cast<ScriptActionType>();

        public ICommand AddActionCommand { get; private set; }
        public ICommand RemoveActionCommand { get; private set; }

        
        public MainWindow()
        {
            InitializeComponentSafe();

            Loaded += (s, e) =>
            {
                if (Environment.GetCommandLineArgs().Contains("-hidden"))
                {
                    Hide();
                }
            };

            SelectKeyCommand = new RelayCommand<VisualKeyViewModel>(k => 
            {
                SelectedKey = k;
                _activeAction = k.IsKnob ? k.AllActions[1] : k.AllActions[0]; 
                UpdateActionText();
                
                
                if (!SavedScripts.ContainsKey(_activeAction))
                    SavedScripts[_activeAction] = new ObservableCollection<ScriptAction>();
                CurrentScriptActions = SavedScripts[_activeAction];
            });

            ClearMacroCommand = new RelayCommand<object>(_ => 
            { 
                RecordedSequence.Clear(); 
                IsRecording = false;
                OnPropertyChanged(nameof(CanUpload)); 
            });
            
            DeleteLastCommand = new RelayCommand<object>(_ => 
            { 
                if (RecordedSequence.Count > 0) 
                {
                    RecordedSequence.RemoveAt(RecordedSequence.Count - 1);
                } 
            });

            UploadCommand = new RelayCommand<object>(_ => UploadToDevice(), _ => CanUpload);

            
            AddActionCommand = new RelayCommand<object>(_ => 
            {
                CurrentScriptActions.Add(new ScriptAction { Type = ScriptActionType.RunAppOrUrl });
            });

            RemoveActionCommand = new RelayCommand<ScriptAction>(action => 
            {
                CurrentScriptActions.Remove(action);
            });

            OnPropertyChanged(nameof(SelectKeyCommand));
            OnPropertyChanged(nameof(ClearMacroCommand));
            OnPropertyChanged(nameof(DeleteLastCommand));
            OnPropertyChanged(nameof(UploadCommand));
            OnPropertyChanged(nameof(AddActionCommand));
            OnPropertyChanged(nameof(RemoveActionCommand));

            LoadScriptsFromJson();
            LoadFilesAndData();
            InitializeUsb();

            _notifyIcon = new WinForms.NotifyIcon
            {
                Icon = SystemIcons.Information, 
                Visible = true,
                Text = "MacroPad Daemon"
            };

            var contextMenu = new WinForms.ContextMenuStrip();
            contextMenu.Items.Add("Ouvrir", null, (s, args) =>
            {
                this.Show();
                this.WindowState = WindowState.Normal;
                this.Activate(); 
            });
            contextMenu.Items.Add("Quitter", null, (s, args) =>
            {
                _isReallyClosing = true; 
                System.Windows.Application.Current.Shutdown(); 
            });
            _notifyIcon.ContextMenuStrip = contextMenu;

            _notifyIcon.DoubleClick += (s, args) =>
            {
                this.Show();
                this.WindowState = WindowState.Normal;
                this.Activate(); 
            };

            _hook = new KeyboardHook();
            _hook.OnKeyPressRelease += Hook_OnKeyPressRelease;

            _usbTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _usbTimer.Tick += UsbTimer_Tick;
            _usbTimer.Start();
        }

        private void InitializeComponentSafe()
        {
            var initializeMethod = GetType().GetMethod("InitializeComponent", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (initializeMethod != null)
            {
                initializeMethod.Invoke(this, null);
                return;
            }

            WpfApplication.LoadComponent(this, new Uri("/MacroPad-Reworked;component/MainWindow.xaml", UriKind.Relative));
        }

        private void UpdateActionText()
        {
            if (SelectedKey == null) 
            {
                SelectedActionText = "Select a key on the left...";
                return;
            }

            if (SelectedKey.IsKnob)
            {
                string actionName = _activeAction == SelectedKey.AllActions[0] ? "Turn Left" :
                                    _activeAction == SelectedKey.AllActions[2] ? "Turn Right" : "Push (Click)";
                SelectedActionText = $"Knob {SelectedKey.Name} - {actionName}";
            }
            else
            {
                SelectedActionText = $"Button {SelectedKey.Name} ({_activeAction})";
            }
        }

        private void KnobAction_Click(object sender, RoutedEventArgs e)
        {
            if (SelectedKey == null || !SelectedKey.IsKnob) return;
            
            
            if (sender is not WpfButton btn || btn.Tag == null) return;

            string tag = btn.Tag.ToString() ?? string.Empty;

            if (tag == "Left") _activeAction = SelectedKey.AllActions[0];
            else if (tag == "Right") _activeAction = SelectedKey.AllActions[2];
            else _activeAction = SelectedKey.AllActions[1]; // Center/Push

            UpdateActionText();
            
            if (!SavedScripts.ContainsKey(_activeAction))
                SavedScripts[_activeAction] = new ObservableCollection<ScriptAction>();
            CurrentScriptActions = SavedScripts[_activeAction];
        }

        private void LoadFilesAndData()
        {
            try
            {
                var config = _configurationReader.Read(Path.Combine(AppContext.BaseDirectory, "config.txt"));
                if (config != null) _usb.SupportedDevices = config.SupportedDevices;

                var loadedLayouts = _layoutParser.Parse(Path.Combine(AppContext.BaseDirectory, "layouts.txt"));
                if (loadedLayouts != null)
                {
                    foreach (var l in loadedLayouts) Layouts.Add(l);
                    SelectedLayout = Layouts.FirstOrDefault(l => l.Name.Contains("3 buttons 1 knob")) ?? Layouts.FirstOrDefault();
                }
            }
            catch (Exception ex)
            {
                WpfMessageBox.Show("Error loading config.txt or layouts.txt: " + ex.Message);
            }
        }

        private void BuildVisualizer()
        {
            VisualKeys.Clear();
            if (SelectedLayout == null) return;

            double scale = 4.5; 
            foreach (var c in SelectedLayout.Controls)
            {
                VisualKeys.Add(new VisualKeyViewModel
                {
                    Name = c.Name,
                    X = c.Position.X * scale,
                    Y = c.Position.Y * scale,
                    Width = c.Size.X * scale,
                    Height = c.Size.Y * scale,
                    IsKnob = c.Type == ControlType.Knob,
                    AllActions = c.Actions.ToArray()
                });
            }
            SelectedKey = VisualKeys.FirstOrDefault();
            _activeAction = SelectedKey?.AllActions.FirstOrDefault() ?? InputAction.None;
            UpdateActionText();
        }

        private void InitializeUsb()
        {
            _usb.OnConnected += (s, e) =>
            {
                Dispatcher.Invoke(() =>
                {
                    IsConnected = true;
                    StatusIcon = "LanConnect";
                    StatusColor = WpfBrushes.LightGreen;
                    StatusText = $"Connected: {_usb.VendorId}:{_usb.ProductId} (v{_usb.Version})";

                    var matching = Layouts.FirstOrDefault(l => l.Products.Any(p => p.VendorId == _usb.VendorId && p.ProductId == _usb.ProductId));
                    if (matching != null) SelectedLayout = matching;
                });
            };
        }

        private void UsbTimer_Tick(object? sender, EventArgs e)
        {
            if (!_usb.Connect())
            {
                IsConnected = false;
                StatusIcon = "LanDisconnect";
                StatusColor = WpfBrushes.Salmon;
                StatusText = "Disconnected. Please connect your MacroPad via USB...";
            }
            CommandManager.InvalidateRequerySuggested();
        }

        private bool Hook_OnKeyPressRelease(KeyInfo keyInfo)
        {
            if (keyInfo.IsKeyPress)
            {
                
                var activeMods = Keyboard.Modifiers;
                bool hasAllMods = activeMods.HasFlag(ModifierKeys.Control) &&
                                  activeMods.HasFlag(ModifierKeys.Shift) &&
                                  activeMods.HasFlag(ModifierKeys.Alt) &&
                                  activeMods.HasFlag(ModifierKeys.Windows);

                if (hasAllMods)
                {
                    int actionId = Array.IndexOf(GhostKeysMap, keyInfo.Key);

                    if (actionId > 0)
                    {
                        InputAction triggeredAction = (InputAction)actionId;

                        if (SavedScripts.TryGetValue(triggeredAction, out var script) && script.Count > 0)
                        {
                            Dispatcher.BeginInvoke(() => _ = ExecuteScriptAsync(script));
                        }

                        return false;
                    }
                }

                
                if (IsRecording)
                {
                    Dispatcher.Invoke(() =>
                    {
                        if (IsModifierVirtualKey(keyInfo.Key)) return;

                        var keyCode = KeyCodeMapper.Map(keyInfo.Key);
                        if (keyCode != KeyCode.None)
                        {
                            var mods = MapModifiers();
                            var shouldAdd = RecordedSequence.Count == 0;

                            if (RecordedSequence.Count > 0)
                            {
                                var last = RecordedSequence.Last();
                                if (last.Code != keyCode || last.Mods != mods) shouldAdd = true;
                                else if ((DateTime.UtcNow - last.Timestamp).TotalMilliseconds > DuplicateThresholdMs) shouldAdd = true;
                            }

                            if (shouldAdd)
                                RecordedSequence.Add(new SequenceItemViewModel { Code = keyCode, Mods = mods, Timestamp = DateTime.UtcNow });
                        }
                    });
                    return false; 
                }
            }

            return true; 
        }

        private void MainWindow_PreviewKeyDown(object sender, WpfKeyEventArgs e)
        {
            if (Keyboard.FocusedElement is not WpfTextBox textBox || textBox.Tag as string != "ShortcutEditor" || textBox.DataContext is not ScriptAction action || action.Type != ScriptActionType.Shortcut)
            {
                return;
            }

            e.Handled = true;

            if (e.Key == Key.Escape)
            {
                action.Payload = string.Empty;
                textBox.Text = string.Empty;
                return;
            }

            var token = KeyToShortcutToken(e.Key);
            if (token == null)
            {
                return;
            }

            var currentTokens = action.Payload
                .Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(value => !string.IsNullOrWhiteSpace(value))
                .ToList();

            if (IsShortcutModifierToken(token))
            {
                if (!currentTokens.Any(value => string.Equals(value, token, StringComparison.OrdinalIgnoreCase)))
                {
                    currentTokens.Add(token);
                }
            }
            else
            {
                currentTokens.RemoveAll(value => !IsShortcutModifierToken(value));
                currentTokens.Add(token);
            }

            action.Payload = string.Join("+", currentTokens);
            textBox.Text = action.Payload;
            textBox.CaretIndex = textBox.Text.Length;
        }

        private static bool IsShortcutModifierToken(string token)
        {
            return token.Equals("Ctrl", StringComparison.OrdinalIgnoreCase)
                || token.Equals("Shift", StringComparison.OrdinalIgnoreCase)
                || token.Equals("Maj", StringComparison.OrdinalIgnoreCase)
                || token.Equals("Alt", StringComparison.OrdinalIgnoreCase)
                || token.Equals("Win", StringComparison.OrdinalIgnoreCase)
                || token.Equals("Windows", StringComparison.OrdinalIgnoreCase);
        }

        private static string? KeyToShortcutToken(Key key)
        {
            return key switch
            {
                Key.LeftCtrl or Key.RightCtrl => "Ctrl",
                Key.LeftShift or Key.RightShift => "Shift",
                Key.LeftAlt or Key.RightAlt => "Alt",
                Key.LWin or Key.RWin => "Win",
                Key.A or Key.B or Key.C or Key.D or Key.E or Key.F or Key.G or Key.H or Key.I or Key.J or Key.K or Key.L or Key.M or Key.N or Key.O or Key.P or Key.Q or Key.R or Key.S or Key.T or Key.U or Key.V or Key.W or Key.X or Key.Y or Key.Z => key.ToString(),
                Key.D0 or Key.D1 or Key.D2 or Key.D3 or Key.D4 or Key.D5 or Key.D6 or Key.D7 or Key.D8 or Key.D9 => key.ToString().Substring(1),
                Key.Space => "Space",
                Key.Enter => "Enter",
                Key.Tab => "Tab",
                Key.F1 or Key.F2 or Key.F3 or Key.F4 or Key.F5 or Key.F6 or Key.F7 or Key.F8 or Key.F9 or Key.F10 or Key.F11 or Key.F12 or Key.F13 or Key.F14 or Key.F15 or Key.F16 or Key.F17 or Key.F18 or Key.F19 or Key.F20 or Key.F21 or Key.F22 or Key.F23 or Key.F24 => key.ToString(),
                _ => null
            };
        }

        private Modifier MapModifiers()
        {
            var modifiers = Modifier.None;
            var active = Keyboard.Modifiers;
            if (active.HasFlag(ModifierKeys.Control)) modifiers |= Modifier.LeftCtrl;
            if (active.HasFlag(ModifierKeys.Shift)) modifiers |= Modifier.LeftShift;
            if (active.HasFlag(ModifierKeys.Alt)) modifiers |= Modifier.LeftAlt;
            if (active.HasFlag(ModifierKeys.Windows)) modifiers |= Modifier.LeftWin;
            return modifiers;
        }

        private static bool IsModifierVirtualKey(VirtualKey key)
            => key is VirtualKey.LShiftKey or VirtualKey.RShiftKey or VirtualKey.ShiftKey 
            or VirtualKey.LControlKey or VirtualKey.RControlKey or VirtualKey.ControlKey 
            or VirtualKey.LMenu or VirtualKey.RMenu or VirtualKey.Menu;

        
        private async Task ExecuteScriptAsync(ObservableCollection<ScriptAction> script)
        {
            await Task.Delay(150); 

            foreach (var action in script)
            {
                try
                {
                    switch (action.Type)
                    {
                        case ScriptActionType.RunAppOrUrl:
                            if (!string.IsNullOrWhiteSpace(action.Payload))
                            {
                                Process.Start(new ProcessStartInfo(action.Payload) { UseShellExecute = true });
                            }
                            break;

                        case ScriptActionType.TypeText:
                            if (!string.IsNullOrWhiteSpace(action.Payload))
                            {
                                
                                string safeText = Regex.Replace(action.Payload, "[+^%~(){}]", "{$0}");
                                WinForms.SendKeys.SendWait(safeText);
                            }
                            break;

                        case ScriptActionType.Shortcut:
                            if (!string.IsNullOrWhiteSpace(action.Payload))
                            {
                                ExecuteShortcut(action.Payload);
                            }
                            break;

                        case ScriptActionType.Click:
                            PerformMouseClick(action.ClickButton);
                            break;

                        case ScriptActionType.ChangeVolume:
                            ChangeWindowsVolume(action.NumericValue);
                            break;

                        case ScriptActionType.Delay:
                            if (action.NumericValue > 0)
                            {
                                await Task.Delay(action.NumericValue);
                            }
                            break;
                    }
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"Script Error: {ex.Message}");
                }
            }
        }

        private void ExecuteShortcut(string shortcut)
        {
            var parts = shortcut.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (parts.Length < 2)
            {
                return;
            }

            var modifiers = parts.Take(parts.Length - 1).Select(ParseModifierToken).Where(value => value != 0).ToList();
            var keyToken = parts[^1];

            foreach (var modifier in modifiers)
            {
                keybd_event((byte)modifier, 0, 0, 0);
            }

            var keyCode = ParseVirtualKeyToken(keyToken);
            if (keyCode != 0)
            {
                keybd_event(keyCode, 0, 0, 0);
                keybd_event(keyCode, 0, 2, 0);
            }

            for (int index = modifiers.Count - 1; index >= 0; index--)
            {
                keybd_event((byte)modifiers[index], 0, 2, 0);
            }
        }

        private void PerformMouseClick(MouseButtonModel button)
        {
            if (button is MouseButtonModel.ScrollUp or MouseButtonModel.ScrollDown)
            {
                const uint mouseWheelFlag = 0x0800;
                uint wheelAmount = button == MouseButtonModel.ScrollUp ? 120u : unchecked((uint)-120);
                mouse_event(mouseWheelFlag, 0, 0, wheelAmount, 0);
                return;
            }

            uint downFlag = button switch
            {
                MouseButtonModel.Right => 0x0008,
                MouseButtonModel.Middle => 0x0020,
                _ => 0x0002
            };

            uint upFlag = button switch
            {
                MouseButtonModel.Right => 0x0010,
                MouseButtonModel.Middle => 0x0040,
                _ => 0x0004
            };

            mouse_event(downFlag, 0, 0, 0, 0);
            mouse_event(upFlag, 0, 0, 0, 0);
        }

        private static byte ParseModifierToken(string token)
        {
            return token.Trim().ToLowerInvariant() switch
            {
                "ctrl" or "control" => 0x11,
                "shift" or "maj" => 0x10,
                "alt" => 0x12,
                "win" or "windows" => 0x5B,
                _ => 0
            };
        }

        private static byte ParseVirtualKeyToken(string token)
        {
            token = token.Trim();

            if (token.Length == 1)
            {
                char c = char.ToUpperInvariant(token[0]);
                if (c is >= 'A' and <= 'Z') return (byte)c;
                if (c is >= '0' and <= '9') return (byte)c;
            }

            return token.ToUpperInvariant() switch
            {
                "ENTER" => 0x0D,
                "TAB" => 0x09,
                "ESC" or "ESCAPE" => 0x1B,
                "SPACE" => 0x20,
                "F1" => 0x70,
                "F2" => 0x71,
                "F3" => 0x72,
                "F4" => 0x73,
                "F5" => 0x74,
                "F6" => 0x75,
                "F7" => 0x76,
                "F8" => 0x77,
                "F9" => 0x78,
                "F10" => 0x79,
                "F11" => 0x7A,
                "F12" => 0x7B,
                "F13" => 0x7C,
                "F14" => 0x7D,
                "F15" => 0x7E,
                "F16" => 0x7F,
                "F17" => 0x80,
                "F18" => 0x81,
                "F19" => 0x82,
                "F20" => 0x83,
                "F21" => 0x84,
                "F22" => 0x85,
                "F23" => 0x86,
                "F24" => 0x87,
                _ => 0
            };
        }


        [DllImport("user32.dll")]
        private static extern void mouse_event(uint dwFlags, uint dx, uint dy, uint dwData, int dwExtraInfo);

        [DllImport("user32.dll")]
        static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, int dwExtraInfo);

        private void ChangeWindowsVolume(int percentChange)
        {
            byte key = percentChange > 0 ? (byte)0xAF : (byte)0xAE;
            int times = Math.Abs(percentChange) / 2;
            if (times == 0) times = 1;

            for (int i = 0; i < times; i++)
            {
                keybd_event(key, 0, 0, 0);      // Press
                keybd_event(key, 0, 2, 0);      // Release
            }
        }

        private void UploadToDevice()
        {
            if (_activeAction == InputAction.None || SelectedLayout == null) return;

            var composer = _composerRepository.Get(_usb.ProtocolType, _usb.Version);
            IEnumerable<Report> reports = Enumerable.Empty<Report>();

            if (SelectedTabIndex == 0)
            {
                var keysToSend = RecordedSequence.Select(s => (s.Code, s.Mods)).ToList();
                int maxChars = SelectedLayout.MaxCharacters;

                if (keysToSend.Count > maxChars)
                {
                    WpfMessageBox.Show($"Hardware limit reached: Your device only supports {maxChars} keystrokes per button. Truncating sequence.", "Warning", MessageBoxButton.OK, MessageBoxImage.Warning);
                    keysToSend = keysToSend.Take(maxChars).ToList();
                }

                reports = composer.Key(_activeAction, 1, (ushort)Math.Clamp(Delay, 0, ushort.MaxValue), keysToSend);
            }
            else if (SelectedTabIndex == 1)
            {
                reports = composer.Media(_activeAction, 1, SelectedMediaKey);
            }
            else if (SelectedTabIndex == 2)
            {
                reports = composer.Mouse(_activeAction, 1, SelectedMouseButton, Modifier.None);
            }
            else if (SelectedTabIndex == 3)
            {
                reports = composer.Led(1, SelectedLedMode, SelectedLedColor);
            }
            else if (SelectedTabIndex == 4)
            {
                VirtualKey vKey = GhostKeysMap[(int)_activeAction];
                KeyCode ghostKey = KeyCodeMapper.Map(vKey);
                
                var keysToSend = new List<(KeyCode, Modifier)> { 
                    (ghostKey, Modifier.LeftCtrl | Modifier.LeftShift | Modifier.LeftAlt | Modifier.LeftWin) 
                };
                
                reports = composer.Key(_activeAction, 1, 0, keysToSend);
                WpfMessageBox.Show("Script uploaded! The app will now intercept this button in the background.", "Script Uploaded", MessageBoxButton.OK, MessageBoxImage.Information);
            }

            bool success = true;
            foreach (var report in reports)
            {
                if (!_usb.Write(report))
                {
                    success = false;
                    break;
                }
            }

            if (SelectedTabIndex != 4)
                WpfMessageBox.Show(success ? "Upload Successful!" : "Upload Failed!", "Status", MessageBoxButton.OK, success ? MessageBoxImage.Information : MessageBoxImage.Error);
            
            
            if (SelectedTabIndex == 4) SaveScriptsToJson();
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            
            if (_isReallyClosing)
            {
                
                SaveScriptsToJson(); 
                base.OnClosing(e);
                return;
            }

            
            e.Cancel = true;
            this.Hide();

            if (_isFirstTimeHidden)
            {
                _notifyIcon.ShowBalloonTip(2000, "MacroPad", "L'application tourne en arrière-plan.", WinForms.ToolTipIcon.Info);
                _isFirstTimeHidden = false;
            }
        }

        protected override void OnClosed(EventArgs e)
        {
            _notifyIcon.Dispose();
            _hook?.Dispose();
            base.OnClosed(e);
        }

        
        private void SaveScriptsToJson()
        {
            try
            {
                var json = JsonSerializer.Serialize(SavedScripts, new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(_scriptsFilePath, json);
            }
            catch (Exception ex) { Debug.WriteLine("Erreur de sauvegarde : " + ex.Message); }
        }

        
        private void LoadScriptsFromJson()
        {
            try
            {
                if (File.Exists(_scriptsFilePath))
                {
                    var json = File.ReadAllText(_scriptsFilePath);
                    var loaded = JsonSerializer.Deserialize<Dictionary<InputAction, ObservableCollection<ScriptAction>>>(json);
                    if (loaded != null) SavedScripts = loaded;
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine("Erreur de chargement : " + ex.Message);
                
                SavedScripts = new Dictionary<InputAction, ObservableCollection<ScriptAction>>();
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string? propertyName = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

    public class VisualKeyViewModel : INotifyPropertyChanged
    {
        public string Name { get; set; } = "";
        public double X { get; set; }
        public double Y { get; set; }
        public double Width { get; set; }
        public double Height { get; set; }
        public bool IsKnob { get; set; }
        public InputAction[] AllActions { get; set; } = Array.Empty<InputAction>();
        
        private bool _isSelected;
        public bool IsSelected
        {
            get => _isSelected;
            set { _isSelected = value; OnPropertyChanged(); }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string? propertyName = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

    public class SequenceItemViewModel
    {
        public KeyCode Code { get; set; }
        public Modifier Mods { get; set; }
        public DateTime Timestamp { get; set; }
        
        public string DisplayText
        {
            get
            {
                string text = "";
                if (Mods.HasFlag(Modifier.LeftCtrl) || Mods.HasFlag(Modifier.RightCtrl)) text += "Ctrl + ";
                if (Mods.HasFlag(Modifier.LeftShift) || Mods.HasFlag(Modifier.RightShift)) text += "Shift + ";
                if (Mods.HasFlag(Modifier.LeftAlt) || Mods.HasFlag(Modifier.RightAlt)) text += "Alt + ";
                if (Mods.HasFlag(Modifier.LeftWin) || Mods.HasFlag(Modifier.RightWin)) text += "Win + ";
                text += Code.ToString();
                return text;
            }
        }
    }

    public class RelayCommand<T> : ICommand
    {
        private readonly Action<T> _execute;
        private readonly Func<T, bool>? _canExecute;

        public RelayCommand(Action<T> execute, Func<T, bool>? canExecute = null)
        {
            _execute = execute;
            _canExecute = canExecute;
        }

        public bool CanExecute(object? parameter) => _canExecute == null || _canExecute((T)parameter!);
        public void Execute(object? parameter) => _execute((T)parameter!);
        public event EventHandler? CanExecuteChanged { add { CommandManager.RequerySuggested += value; } remove { CommandManager.RequerySuggested -= value; } }
    }

    public enum ScriptActionType
    {
        RunAppOrUrl,
        TypeText,
        Shortcut,
        Click,
        ChangeVolume,
        Delay
    }

    public class ScriptAction : INotifyPropertyChanged
    {
        private ScriptActionType _type;
        public ScriptActionType Type
        {
            get => _type;
            set { _type = value; OnPropertyChanged(); }
        }

        private string _payload = "";
        public string Payload
        {
            get => _payload;
            set { _payload = value; OnPropertyChanged(); }
        }

        private int _numericValue;
        public int NumericValue
        {
            get => _numericValue;
            set { _numericValue = value; OnPropertyChanged(); }
        }

        private MouseButtonModel _clickButton = MouseButtonModel.Left;
        public MouseButtonModel ClickButton
        {
            get => _clickButton;
            set { _clickButton = value; OnPropertyChanged(); }
        }

        public IEnumerable<MouseButtonModel> MouseButtonOptions { get; } = new[]
        {
            MouseButtonModel.Left,
            MouseButtonModel.Middle,
            MouseButtonModel.Right,
            MouseButtonModel.ScrollUp,
            MouseButtonModel.ScrollDown
        };

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string? propertyName = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}