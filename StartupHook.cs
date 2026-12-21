using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

public static class StartupHook
{
	[UnmanagedFunctionPointer(CallingConvention.StdCall, CharSet = CharSet.Unicode)]
	private delegate int NativeInitDelegate(string dictPath);

	[UnmanagedFunctionPointer(CallingConvention.StdCall)]
	private delegate void NativeSetEnabledDelegate(int enabled);

	[UnmanagedFunctionPointer(CallingConvention.StdCall, CharSet = CharSet.Unicode)]
	private delegate void NativeSetLogDelegate(string path);

	private static readonly string DictDir = ResolveDictDir();

	private static readonly string LogPath = Path.Combine(DictDir, "zh.log");

	private static readonly string MenuPath = Path.Combine(DictDir, "menu_dump.txt");

	private static bool chinese = true;

	private static readonly ConditionalWeakTable<DependencyObject, Dictionary<DependencyProperty, string>> originals = new ConditionalWeakTable<DependencyObject, Dictionary<DependencyProperty, string>>();

	private const string OwnTag = "GaeaZh.Own";

	private static int rememberFail = 0;

	private static readonly string LangPath = Path.Combine(DictDir, "lang.txt");

	private static nint nativeDll = IntPtr.Zero;

	private static NativeSetEnabledDelegate nativeSetEnabled;

	private static readonly Dictionary<string, string> map = new Dictionary<string, string>(StringComparer.Ordinal);

	private static readonly Dictionary<string, string> normMap = new Dictionary<string, string>(StringComparer.Ordinal);

	private static readonly HashSet<string> normAmbiguous = new HashSet<string>(StringComparer.Ordinal);

	private static readonly Dictionary<string, string> mnemonicMap = new Dictionary<string, string>(StringComparer.Ordinal);

	private static readonly HashSet<string> mnemonicAmbiguous = new HashSet<string>(StringComparer.Ordinal);

	private static readonly Regex rxIndexed = new Regex("^[0-9]{1,2}[^\\p{L}\\p{N}]+(.+)$", RegexOptions.Compiled);

	private static readonly Dictionary<string, string> lookupCache = new Dictionary<string, string>(StringComparer.Ordinal);

	private static readonly HashSet<DependencyObject> tipVisited = new HashSet<DependencyObject>();

	private static readonly List<DependencyProperty> props = new List<DependencyProperty>();

	private static readonly List<string> menuLines = new List<string>();

	private static readonly HashSet<string> misses = new HashSet<string>();

	private static readonly List<KeyValuePair<string, string>> prefixes = new List<KeyValuePair<string, string>>
	{
		new KeyValuePair<string, string>("Mask Out ", "遮罩输出 "),
		new KeyValuePair<string, string>("Mask ", "遮罩 "),
		new KeyValuePair<string, string>("Layer ", "图层 "),
		new KeyValuePair<string, string>("Graph ", "图形 "),
		new KeyValuePair<string, string>("Band ", "频段 "),
		new KeyValuePair<string, string>("Map ", "贴图 "),
		new KeyValuePair<string, string>("Autosave Entry", "自动保存记录")
	};

	private static readonly List<KeyValuePair<string, string>> loosePrefixes = new List<KeyValuePair<string, string>>
	{
		new KeyValuePair<string, string>("Output size will be ", "输出尺寸将为 "),
		new KeyValuePair<string, string>("Output size will be", "输出尺寸将为")
	};

	private static int hits = 0;

	private static int restoreSeen = 0;

	private static int restoreDone = 0;

	private static int ticks = 0;

	private static bool menuDumped = false;

	private static int dictFiles = 0;

	private static DispatcherTimer timer;

	private static readonly bool ProbeToggleMode = Environment.GetEnvironmentVariable("GAEAZH_PROBE") == "toggle";

	private static readonly bool ProbeCloseMode = Environment.GetEnvironmentVariable("GAEAZH_PROBE") == "close";

	private static bool probeFired = false;

	private static readonly bool DevMode = Environment.GetEnvironmentVariable("GAEAZH_DEV") == "1";

	private static readonly Regex rxMem = new Regex("^Memory Statistics\\s+Total Cache: (.+?)\\s+Hot Memory: (.+?)\\s+Warm Memory: (.+?)\\s+Other Uses: (.+?)\\s+Total Memory: (.+)$", RegexOptions.Compiled);

	private static readonly Regex rxRegion = new Regex("^Current region : (.+)$", RegexOptions.Compiled);

	private sealed class FormatTemplate
	{
		public Regex Pattern;

		public string Translation;
	}

	private static readonly List<FormatTemplate> formatTemplates = new List<FormatTemplate>();

	private static readonly Regex rxPlaceholder = new Regex("\\{(\\d+)(?::[^}]*)?\\}", RegexOptions.Compiled);

	private static bool updateButtonLogged = false;

	private static bool updateNoticeLogged = false;

	private static MenuItem langButton;

	private static MenuItem brandLabel;

	private static Menu hostMenu;

	private static readonly RoutedCommand ToggleLangCommand = new RoutedCommand();

	private static bool commandBound = false;

	private static readonly Brush ActiveBrush = new SolidColorBrush(Color.FromRgb(217, 164, 65));

	private static readonly Brush IdleBrush = new SolidColorBrush(Color.FromRgb(122, 122, 122));

	private static readonly Brush BrandBrush = new SolidColorBrush(Color.FromRgb(110, 123, 140));

	private static TextBlock brandText;

	private static TextBlock zhText;

	private static TextBlock enText;

	private static TextBlock sepText;

	private static DateTime lastToggle = DateTime.MinValue;

	private const string BilibiliUrl = "https://space.bilibili.com/177308205";

	private static bool optionsOpened = false;

	private static string ResolveDictDir()
	{
		string environmentVariable = Environment.GetEnvironmentVariable("GAEAZH_DICT");
		if (!string.IsNullOrEmpty(environmentVariable) && Directory.Exists(environmentVariable))
		{
			return environmentVariable;
		}
		string text = "";
		try
		{
			text = Path.GetDirectoryName(typeof(StartupHook).Assembly.Location);
		}
		catch
		{
		}
		if (!string.IsNullOrEmpty(text))
		{
			string text2 = Path.Combine(text, "dict");
			if (Directory.Exists(text2))
			{
				return text2;
			}
		}
		return text;
	}

	private static void Remember(DependencyObject o, DependencyProperty dp, string en)
	{
		try
		{
			Dictionary<DependencyProperty, string> orCreateValue = originals.GetOrCreateValue(o);
			if (!orCreateValue.ContainsKey(dp))
			{
				orCreateValue[dp] = en;
			}
		}
		catch (Exception ex)
		{
			if (rememberFail++ < 3)
			{
				Log("Remember 失败: " + ex.GetType().Name + " " + ex.Message);
			}
		}
	}

	[Obfuscation(Feature = "ultra", Exclude = false)]
	private static void LoadLang()
	{
		try
		{
			if (File.Exists(LangPath) && File.ReadAllText(LangPath).Trim().ToLowerInvariant() == "en")
			{
				chinese = false;
			}
		}
		catch
		{
		}
	}

	[Obfuscation(Feature = "ultra", Exclude = false)]
	private static void SaveLang()
	{
		try
		{
			File.WriteAllText(LangPath, chinese ? "zh" : "en", new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
		}
		catch
		{
		}
		if (nativeSetEnabled != null)
		{
			try
			{
				nativeSetEnabled(chinese ? 1 : 0);
			}
			catch
			{
			}
		}
	}

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
	private static extern nint LoadLibraryW(string lpFileName);

	[DllImport("kernel32.dll", CharSet = CharSet.Ansi, SetLastError = true)]
	private static extern nint GetProcAddress(nint hModule, string lpProcName);

	[DllImport("user32.dll", SetLastError = true)]
	private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

	[DllImport("user32.dll", SetLastError = true)]
	private static extern bool UnhookWindowsHookEx(IntPtr hhk);

	[DllImport("user32.dll")]
	private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

	[DllImport("user32.dll")]
	private static extern IntPtr GetForegroundWindow();

	[DllImport("user32.dll")]
	private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
	private static extern IntPtr GetModuleHandleW(string lpModuleName);

	private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

	[StructLayout(LayoutKind.Sequential)]
	private struct KBDLLHOOKSTRUCT
	{
		public uint vkCode;

		public uint scanCode;

		public uint flags;

		public uint time;

		public IntPtr dwExtraInfo;
	}

	private const int WH_KEYBOARD_LL = 13;

	private const int WM_KEYDOWN = 0x0100;

	private const int WM_KEYUP = 0x0101;

	private const int WM_SYSKEYDOWN = 0x0104;

	private const int WM_SYSKEYUP = 0x0105;

	private const uint VK_CAPITAL = 0x14;

	private static LowLevelKeyboardProc keyboardProc;

	private static IntPtr keyboardHook = IntPtr.Zero;

	private static bool capsToggleDown = false;

	[Obfuscation(Feature = "ultra", Exclude = false)]
	private static string FindNativeDll()
	{
		string environmentVariable = Environment.GetEnvironmentVariable("GAEAZH_NATIVE");
		if (!string.IsNullOrEmpty(environmentVariable) && File.Exists(environmentVariable))
		{
			return environmentVariable;
		}
		string text = "";
		try
		{
			text = Path.GetDirectoryName(typeof(StartupHook).Assembly.Location);
		}
		catch
		{
		}
		if (!string.IsNullOrEmpty(text))
		{
			string text2 = Path.Combine(text, "GaeaZhNative.dll");
			if (File.Exists(text2))
			{
				return text2;
			}
			text2 = Path.GetFullPath(Path.Combine(text, "..\\..\\..\\native\\out\\GaeaZhNative.dll"));
			if (File.Exists(text2))
			{
				return text2;
			}
		}
		return null;
	}

	[Obfuscation(Feature = "ultra", Exclude = false)]
	private static void WriteMergedDict(string path)
	{
		StringBuilder stringBuilder = new StringBuilder();
		foreach (KeyValuePair<string, string> item in map)
		{
			if (item.Key.IndexOf('\t') < 0 && item.Key.IndexOf('\n') < 0)
			{
				stringBuilder.Append(item.Key).Append('\t').Append(item.Value)
					.Append("\r\n");
			}
		}
		File.WriteAllText(path, stringBuilder.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
	}

	[Obfuscation(Feature = "ultra", Exclude = false)]
	private static void InitNativeHook()
	{
		try
		{
			string text = FindNativeDll();
			if (text == null)
			{
				Log("未找到 GaeaZhNative.dll，原生对话框保持英文");
				return;
			}
			string text2 = Path.Combine(DictDir, "native-dict.txt");
			WriteMergedDict(text2);
			nativeDll = LoadLibraryW(text);
			if (nativeDll == IntPtr.Zero)
			{
				Log("加载 GaeaZhNative.dll 失败");
				return;
			}
			nint procAddress = GetProcAddress(nativeDll, "GaeaZhNative_Init");
			if (procAddress == IntPtr.Zero)
			{
				Log("GaeaZhNative.dll 里没有 GaeaZhNative_Init 导出");
				return;
			}
			NativeInitDelegate nativeInitDelegate = (NativeInitDelegate)Marshal.GetDelegateForFunctionPointer(procAddress, typeof(NativeInitDelegate));
			nint procAddress2 = GetProcAddress(nativeDll, "GaeaZhNative_SetEnabled");
			if (procAddress2 != IntPtr.Zero)
			{
				nativeSetEnabled = (NativeSetEnabledDelegate)Marshal.GetDelegateForFunctionPointer(procAddress2, typeof(NativeSetEnabledDelegate));
			}
			if (DevMode)
			{
				nint procAddress3 = GetProcAddress(nativeDll, "GaeaZhNative_SetLogPath");
				if (procAddress3 != IntPtr.Zero)
				{
					((NativeSetLogDelegate)Marshal.GetDelegateForFunctionPointer(procAddress3, typeof(NativeSetLogDelegate)))(Path.Combine(DictDir, "native-strings.txt"));
				}
			}
			int num = nativeInitDelegate(text2);
			if (num >= 0)
			{
				if (nativeSetEnabled != null)
				{
					nativeSetEnabled(chinese ? 1 : 0);
				}
				Log("原生对话框挂钩已装，词条 " + num + " 条");
			}
			else
			{
				Log("原生对话框挂钩失败，错误码 " + num + "（-1 参数错 / -2 加载 comctl32 失败 / -3 找不到导出 / -4 Attach 失败 / -5 Commit 失败）");
			}
		}
		catch (Exception ex)
		{
			Log("原生挂钩初始化异常: " + ex.Message);
		}
	}

	private static void Reg(DependencyProperty dp)
	{
		if (dp != null && !props.Contains(dp))
		{
			props.Add(dp);
		}
	}


	[Obfuscation(Feature = "mutation", Exclude = false)]
	private static Assembly ResolveExtraAssembly(System.Runtime.Loader.AssemblyLoadContext ctx, AssemblyName name)
	{
		try
		{
			string simple = name == null ? null : name.Name;
			if (simple == null) return null;
			if (simple != "0Harmony" && simple != "HarmonyLib") return null;
			string dir = null;
			try { dir = Path.GetDirectoryName(typeof(StartupHook).Assembly.Location); } catch { }
			if (string.IsNullOrEmpty(dir)) dir = AppContext.BaseDirectory;
			if (string.IsNullOrEmpty(dir)) return null;
			string path = Path.Combine(dir, "0Harmony.dll");
			if (File.Exists(path)) return ctx.LoadFromAssemblyPath(path);
		}
		catch
		{
		}
		return null;
	}

	[Obfuscation(Feature = "mutation", Exclude = false)]
	public static void Initialize()
	{
		try
		{
			Environment.SetEnvironmentVariable("DOTNET_STARTUP_HOOKS", null);
		}
		catch
		{
		}
		try
		{
			// Gaea.deps.json 里没有 0Harmony，默认上下不会从应用目录解析它；
			// 不手动解析的话 ZombieWindowGuard 的类型初始化会失败。
			System.Runtime.Loader.AssemblyLoadContext.Default.Resolving += ResolveExtraAssembly;
		}
		catch
		{
		}
		try
		{
			Assembly.Load("PresentationFramework");
		}
		catch
		{
			return;
		}
		try
		{
			Init();
		}
		catch (Exception ex)
		{
			try
			{
				Log("初始化失败: " + ex.GetType().Name + " " + ex.Message);
			}
			catch
			{
			}
		}
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static void Init()
	{
		Reg(TextBlock.TextProperty);
		Reg(ContentControl.ContentProperty);
		Reg(HeaderedContentControl.HeaderProperty);
		Reg(HeaderedItemsControl.HeaderProperty);
		Reg(Window.TitleProperty);
		Reg(Run.TextProperty);
		Reg(ToolTipService.ToolTipProperty);
		Reg(FrameworkElement.ToolTipProperty);
		Reg(ContentControl.ContentProperty);
		Reg(AccessText.TextProperty);
		LoadDict();
		BuildNormMap();
		BuildFormatTemplates();
		LoadLang();
		Log("字典 " + map.Count + " 条，文件 " + dictFiles + " 个；语言=" + (chinese ? "中文" : "英文"));
		if (Environment.GetEnvironmentVariable("GAEAZH_NO_NATIVE") != "1")
		{
			InitNativeHook();
		}
		if (DevMode)
		{
			NativeDialogWatcher.DumpPath = Path.Combine(DictDir, "native-windows.txt");
			NativeDialogWatcher.Log = Log;
			NativeDialogWatcher.Start();
		}
				try
		{
			ZombieWindowGuard.Log = Log;
			ZombieWindowGuard.Start();
		}
		catch
		{
		}
		Thread thread = new Thread(WaitForApp);
		thread.IsBackground = true;
		thread.Start();
	}

	private static void WaitForApp()
	{
		for (int i = 0; i < 900; i++)
		{
			if (Application.Current != null)
			{
				break;
			}
			Thread.Sleep(100);
		}
		if (Application.Current == null)
		{
			Log("等不到 Application，放弃");
		}
		else
		{
			((DispatcherObject)Application.Current).Dispatcher.InvokeAsync((Action)StartTimer, (DispatcherPriority)9);
		}
	}

	private static void StartTimer()
	{
		//IL_000b: Unknown result type (might be due to invalid IL or missing references)
		//IL_0015: Expected Obj, but got Unknown
		try
		{
			timer = new DispatcherTimer((DispatcherPriority)4, ((DispatcherObject)Application.Current).Dispatcher);
			timer.Interval = TimeSpan.FromMilliseconds(250.0);
			timer.Tick += OnTick;
			timer.Start();
			Log("定时器已启动");
			try
			{
				EventManager.RegisterClassHandler(typeof(ContextMenu), ContextMenu.OpenedEvent, new RoutedEventHandler(OnContextMenuOpened));
				EventManager.RegisterClassHandler(typeof(MenuItem), MenuItem.SubmenuOpenedEvent, new RoutedEventHandler(OnSubmenuOpened));
				Log("菜单打开事件挂钩已装");
			}
			catch (Exception ex)
			{
				Log("菜单打开事件挂钩失败: " + ex.Message);
			}
		}
		catch (Exception ex)
		{
			Log("定时器启动失败: " + ex.Message);
		}
	}

	[Obfuscation(Feature = "mutation", Exclude = false)]
	private static void OnTick(object sender, EventArgs e)
	{
		ticks++;
		try
		{
			Pass();
		}
		catch
		{
		}
		if (ticks % 8 == 0)
		{
			EnsureMenuWidgets();
		}
		if (ticks % 4 == 0)
		{
			HideUpdateButton();
		}
		if (ticks % 8 == 0)
		{
			HideUpdateNotice();
		}
		if (!DevMode)
		{
			return;
		}
		if (ticks == 8 && !menuDumped)
		{
			menuDumped = true;
			try
			{
				File.WriteAllText(MenuPath, string.Join("\r\n", menuLines.ToArray()), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
				Log("菜单dump " + menuLines.Count + " 行");
			}
			catch (Exception ex)
			{
				Log("菜单dump失败 " + ex.Message);
			}
		}
		if (ticks % 20 == 0)
		{
			WriteMisses();
			Log("心跳 " + ticks + " 轮，命中 " + hits + " 次，未收录 " + misses.Count + " 条；还原 试" + restoreSeen + "/成" + restoreDone);
		}
		if (ticks == 30 && !optionsOpened && !ProbeCloseMode)
		{
			TryOpenOptions();
		}
		ProbeClose(ticks);
		ProbeToggle(ticks);
	}

	private static void ProbeToggle(int ticks)
	{
		if (ProbeToggleMode)
		{
			switch (ticks)
			{
			case 80:
				Log("探针：切换到英文");
				ToggleLanguage("probe80");
				break;
			case 400:
				Log("探针：切回中文");
				ToggleLanguage("probe400");
				break;
			}
		}
	}

	private static bool ClickMenuByHeader(ItemsControl ic, int depth, string[] needles)
	{
		if (ic == null || depth > 5)
		{
			return false;
		}
		try
		{
			foreach (object item in (IEnumerable)ic.Items)
			{
				if (!(item is MenuItem menuItem) || IsOwn((DependencyObject)(object)menuItem))
				{
					continue;
				}
				string text = HeaderText(menuItem);
				for (int i = 0; i < needles.Length; i++)
				{
					if (text.IndexOf(needles[i], StringComparison.OrdinalIgnoreCase) >= 0)
					{
						MethodInfo method = typeof(MenuItem).GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic);
						if (method == null)
						{
							Log("点击失败：找不到 MenuItem.OnClick  " + text);
							return false;
						}
						try
						{
							ParameterInfo[] parameters = method.GetParameters();
							method.Invoke(menuItem, (parameters.Length == 0) ? null : new object[parameters.Length]);
						}
						catch (Exception ex)
						{
							Exception ex2 = ex.InnerException ?? ex;
							Log("点击 [" + text + "] 时异常: " + ex2.GetType().Name + " " + ex2.Message);
							return false;
						}
						Log("已点击菜单项 [" + text + "]");
						return true;
					}
				}
				if (menuItem.Items.Count > 0 && ClickMenuByHeader(menuItem, depth + 1, needles))
				{
					return true;
				}
			}
		}
		catch (Exception ex3)
		{
			Log("遍历菜单异常(depth=" + depth + "): " + ex3.Message);
		}
		return false;
	}

	private static bool ClickMainMenu(string[] needles)
	{
		foreach (Window window in Application.Current.Windows)
		{
			List<Menu> list = new List<Menu>();
			CollectMenusList((DependencyObject)(object)window, list, 0);
			Log("  " + ((object)window).GetType().Name + " 里有 " + list.Count + " 个 Menu");
			foreach (Menu item in list)
			{
				StringBuilder stringBuilder = new StringBuilder();
				bool flag = false;
				foreach (object item2 in (IEnumerable)item.Items)
				{
					if (item2 is MenuItem mi)
					{
						string text = HeaderText(mi);
						stringBuilder.Append("[").Append(text).Append("]");
						if (text.IndexOf("帮助", StringComparison.Ordinal) >= 0 || text.IndexOf("Help", StringComparison.OrdinalIgnoreCase) >= 0)
						{
							flag = true;
						}
					}
				}
				Log("    Menu 顶层项: " + stringBuilder.ToString() + (flag ? "  <= 主菜单" : ""));
				if (flag && ClickMenuByHeader(item, 0, needles))
				{
					return true;
				}
			}
		}
		return false;
	}

	private static void ProbeClose(int ticks)
	{
		if (!ProbeCloseMode)
		{
			return;
		}
		try
		{
			switch (ticks)
			{
			case 100:
			{
				string[] array = new string[6] { "执行网络构建", "Execute Network Build", "构建并导出", "Build and Export", "执行批量构建", "Execute Batch Build" };
				bool flag = false;
				string[] array2 = array;
				foreach (string text in array2)
				{
					if (ClickMainMenu(new string[1] { text }))
					{
						Log("探针：点「" + text + "」，观察是否弹原生窗口");
						flag = true;
						break;
					}
				}
				if (!flag)
				{
					Log("探针：没找到候选菜单项");
				}
				break;
			}
			case 160:
				if (!probeFired)
				{
					probeFired = true;
					foreach (Window window3 in Application.Current.Windows)
					{
						Log("窗口: " + ((object)window3).GetType().FullName + " / [" + window3.Title + "] / " + (window3.IsActive ? "active" : "-"));
					}
					Window mainWindow = Application.Current.MainWindow;
					if (mainWindow != null)
					{
						Log("探针：关闭主窗口");
						mainWindow.Close();
					}
					break;
				}
				goto default;
			default:
				if (ticks != 185 && ticks != 195 && ticks != 205)
				{
					break;
				}
				{
					foreach (Window window4 in Application.Current.Windows)
					{
						if (window4 != Application.Current.MainWindow)
						{
							Log("探针：记录并关闭对话框 [" + window4.Title + "] " + ((object)window4).GetType().FullName);
							window4.Close();
						}
					}
					break;
				}
			}
		}
		catch (Exception ex)
		{
			Log("探针出错: " + ex.Message);
		}
	}

	[Obfuscation(Feature = "ultra", Exclude = false)]
	private static void LoadDict()
	{
		string[] files;
		try
		{
			files = Directory.GetFiles(DictDir, "*.txt");
		}
		catch (Exception ex)
		{
			Log("目录读取失败: " + ex.Message);
			return;
		}
		Array.Sort(files, StringComparer.OrdinalIgnoreCase);
		string[] array = files;
		foreach (string path in array)
		{
			string fileName = Path.GetFileName(path);
			if (fileName.Equals("zh.log", StringComparison.OrdinalIgnoreCase) || fileName.Equals("menu_dump.txt", StringComparison.OrdinalIgnoreCase) || fileName.Equals("menu_clean.txt", StringComparison.OrdinalIgnoreCase) || fileName.Equals("untranslated.txt", StringComparison.OrdinalIgnoreCase) || fileName.Equals("native-dict.txt", StringComparison.OrdinalIgnoreCase) || fileName.Equals("native-windows.txt", StringComparison.OrdinalIgnoreCase) || fileName.Equals("native-strings.txt", StringComparison.OrdinalIgnoreCase) || fileName.Equals("lang.txt", StringComparison.OrdinalIgnoreCase))
			{
				continue;
			}
			try
			{
				string[] array2 = File.ReadAllLines(path, Encoding.UTF8);
				for (int j = 0; j < array2.Length; j++)
				{
					string text = array2[j].TrimEnd('\r', '\n');
					if (text.Length == 0 || text[0] == '#')
					{
						continue;
					}
					int num = text.IndexOf('\t');
					if (num < 0)
					{
						num = text.IndexOf('=');
					}
					if (num <= 0)
					{
						continue;
					}
					string text2 = Unescape(text.Substring(0, num));
					string text3 = Unescape(text.Substring(num + 1).Trim());
					if (text3.Length != 0)
					{
						if (text2.Length > 0)
						{
							map[text2] = text3;
						}
						string text4 = text2.Trim();
						if (text4.Length > 0 && text4 != text2)
						{
							map[text4] = text3;
						}
					}
				}
				dictFiles++;
			}
			catch (Exception ex2)
			{
				Log("读取失败 " + fileName + ": " + ex2.Message);
			}
		}
	}

	private static void Log(string s)
	{
		try
		{
			File.AppendAllText(LogPath, DateTime.Now.ToString("HH:mm:ss") + "  " + s + "\r\n", new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
		}
		catch
		{
		}
	}

	private static bool HasCjk(string s)
	{
		foreach (char c in s)
		{
			if ((c >= '㐀' && c <= '鿿') || (c >= '\u3000' && c <= '〿') || (c >= '\uff00' && c <= '\uffef'))
			{
				return true;
			}
		}
		return false;
	}

	private static bool AllDigits(string s)
	{
		if (s.Length == 0)
		{
			return false;
		}
		foreach (char c in s)
		{
			if (c < '0' || c > '9')
			{
				return false;
			}
		}
		return true;
	}

	[Obfuscation(Feature = "mutation", Exclude = false)]
	private static string Unescape(string s)
	{
		if (s.IndexOf('\\') < 0)
		{
			return s;
		}
		StringBuilder stringBuilder = new StringBuilder(s.Length);
		for (int i = 0; i < s.Length; i++)
		{
			char c = s[i];
			if (c == '\\' && i + 1 < s.Length)
			{
				switch (s[i + 1])
				{
				case 'n':
					stringBuilder.Append('\n');
					i++;
					continue;
				case 't':
					stringBuilder.Append('\t');
					i++;
					continue;
				case 'r':
					stringBuilder.Append('\r');
					i++;
					continue;
				case '\\':
					stringBuilder.Append('\\');
					i++;
					continue;
				}
			}
			stringBuilder.Append(c);
		}
		return stringBuilder.ToString();
	}

	[Obfuscation(Feature = "mutation", Exclude = false)]
	private static string Lookup(string s)
	{
		if (map.TryGetValue(s, out var value))
		{
			return value;
		}
		if (lookupCache.TryGetValue(s, out var cached))
		{
			return cached;
		}
		string result = LookupCore(s);
		if (lookupCache.Count < 50000)
		{
			lookupCache[s] = result;
		}
		return result;
	}

	[Obfuscation(Feature = "mutation", Exclude = false)]
	private static string LookupCore(string s)
	{
		if (map.TryGetValue(s, out var value))
		{
			return value;
		}
		string variant = LookupVariant(s);
		if (variant != null)
		{
			return variant;
		}
		string normalized = Normalize(s);
		if (normalized.Length > 0 && !normAmbiguous.Contains(normalized) && normMap.TryGetValue(normalized, out var normalizedValue))
		{
			return normalizedValue;
		}
		Match match = rxMem.Match(s);
		if (match.Success)
		{
			return "内存统计  缓存总计: " + match.Groups[1].Value + "  热内存: " + match.Groups[2].Value + "  温内存: " + match.Groups[3].Value + "  其他占用: " + match.Groups[4].Value + "  内存总计: " + match.Groups[5].Value;
		}
		match = rxRegion.Match(s);
		if (match.Success)
		{
			string text = (map.TryGetValue(match.Groups[1].Value, out value) ? value : match.Groups[1].Value);
			return "当前区域：" + text;
		}
		string templated = ApplyFormatTemplate(s);
		if (templated != null)
		{
			return templated;
		}
		if (s.IndexOf("Distance 2D:", StringComparison.Ordinal) >= 0)
		{
			return s.Replace("(measurements readout)", "（测量读数）").Replace("Distance 2D:", "距离 2D:").Replace("Distance 3D:", "距离 3D:")
				.Replace("Difference:", "差值:");
		}
		if (s.EndsWith(" (Ground Layer)", StringComparison.Ordinal))
		{
			string text2 = s.Substring(0, s.Length - " (Ground Layer)".Length);
			return (map.TryGetValue(text2, out value) ? value : text2) + "（地面图层）";
		}
		match = Regex.Match(s, "^(.+?) \\(Score: (.+?)\\)$");
		if (match.Success)
		{
			string obj = (map.TryGetValue(match.Groups[1].Value, out value) ? value : match.Groups[1].Value);
			string text3 = ((match.Groups[2].Value == "Unknown") ? "未知" : match.Groups[2].Value);
			return obj + "（评分：" + text3 + "）";
		}
		if (s.StartsWith("Welcome to Gaea ", StringComparison.Ordinal))
		{
			return "欢迎使用 Gaea " + s.Substring("Welcome to Gaea ".Length);
		}
		if (s.StartsWith("Gaea - ", StringComparison.Ordinal))
		{
			string text4 = s.Substring("Gaea - ".Length);
			return "Gaea - " + (map.TryGetValue(text4, out value) ? value : text4);
		}
		for (int i = 0; i < prefixes.Count; i++)
		{
			string key = prefixes[i].Key;
			if (s.Length > key.Length && s.StartsWith(key, StringComparison.Ordinal))
			{
				string text5 = s.Substring(key.Length);
				if (AllDigits(text5))
				{
					return prefixes[i].Value + text5;
				}
			}
		}
		for (int j = 0; j < loosePrefixes.Count; j++)
		{
			string looseKey = loosePrefixes[j].Key;
			if (s.Length > looseKey.Length && s.StartsWith(looseKey, StringComparison.Ordinal))
			{
				return loosePrefixes[j].Value + s.Substring(looseKey.Length);
			}
		}
		string segmented = LookupSegments(s);
		if (segmented != null)
		{
			return segmented;
		}
		return null;
	}

	[Obfuscation(Feature = "mutation", Exclude = false)]
	private static string Normalize(string s)
	{
		if (string.IsNullOrEmpty(s))
		{
			return string.Empty;
		}
		StringBuilder stringBuilder = new StringBuilder(s.Length);
		bool lastSpace = false;
		foreach (char c in s)
		{
			char ch = c;
			if (ch == '\r' || ch == '\n' || ch == '\t' || ch == ' ')
			{
				ch = ' ';
			}
			if (ch == ' ')
			{
				if (!lastSpace)
				{
					stringBuilder.Append(' ');
				}
				lastSpace = true;
			}
			else
			{
				stringBuilder.Append(ch);
				lastSpace = false;
			}
		}
		return stringBuilder.ToString().Trim();
	}

	[Obfuscation(Feature = "ultra", Exclude = false)]
	private static void BuildFormatTemplates()
	{
		formatTemplates.Clear();
		HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
		foreach (KeyValuePair<string, string> item in map)
		{
			string key = item.Key;
			if (key.Length < 4 || key.IndexOf('{') < 0 || key.IndexOf('}') < 0)
			{
				continue;
			}
			MatchCollection matches = rxPlaceholder.Matches(key);
			if (matches.Count == 0)
			{
				continue;
			}
			StringBuilder sb = new StringBuilder("^");
			int pos = 0;
			HashSet<string> used = new HashSet<string>(StringComparer.Ordinal);
			foreach (Match m in matches)
			{
				sb.Append(Regex.Escape(key.Substring(pos, m.Index - pos)));
				string idx = m.Groups[1].Value;
				if (used.Add(idx))
				{
					sb.Append("(?<g" + idx + ">.+?)");
				}
				else
				{
					sb.Append("\\k<g" + idx + ">");
				}
				pos = m.Index + m.Length;
			}
			sb.Append(Regex.Escape(key.Substring(pos)));
			sb.Append("$");
			string expr = sb.ToString();
			if (!seen.Add(expr))
			{
				continue;
			}
			try
			{
				formatTemplates.Add(new FormatTemplate
				{
					Pattern = new Regex(expr, RegexOptions.Singleline | RegexOptions.Compiled),
					Translation = item.Value
				});
			}
			catch (Exception ex)
			{
				Log("格式模板编译失败: " + key + " / " + ex.Message);
			}
		}
		formatTemplates.Sort((FormatTemplate x, FormatTemplate y) => y.Pattern.ToString().Length.CompareTo(x.Pattern.ToString().Length));
		Log("格式模板 " + formatTemplates.Count + " 条");
	}

	[Obfuscation(Feature = "mutation", Exclude = false)]
	private static string ApplyFormatTemplate(string s, int depth = 0)
	{
		if (formatTemplates.Count == 0 || s.IndexOf('{') >= 0)
		{
			return null;
		}
		for (int i = 0; i < formatTemplates.Count; i++)
		{
			FormatTemplate formatTemplate = formatTemplates[i];
			Match match = formatTemplate.Pattern.Match(s);
			if (!match.Success)
			{
				continue;
			}
			string translation = formatTemplate.Translation;
			return rxPlaceholder.Replace(translation, delegate(Match pm)
			{
				string value = pm.Groups[1].Value;
				Group group = match.Groups["g" + value];
				if (!group.Success)
				{
					return pm.Value;
				}
				string text = group.Value.Trim();
				if (text.Length > 0)
				{
					if (map.TryGetValue(text, out var localized))
					{
						return localized;
					}
					if (depth < 3)
					{
						string nested = ApplyFormatTemplate(text, depth + 1);
						if (nested != null)
						{
							return nested;
						}
					}
				}
				return group.Value;
			});
		}
		return null;
	}

	[Obfuscation(Feature = "ultra", Exclude = false)]
	private static void BuildNormMap()
	{
		foreach (KeyValuePair<string, string> item in map)
		{
			string text = Normalize(item.Key);
			if (text.Length == 0)
			{
				continue;
			}
			if (normMap.TryGetValue(text, out var value))
			{
				if (!string.Equals(value, item.Value, StringComparison.Ordinal))
				{
					normAmbiguous.Add(text);
				}
			}
			else
			{
				normMap[text] = item.Value;
			}
			string mnemonic = StripMnemonic(item.Key);
			if (mnemonic.Length > 0 && !string.Equals(mnemonic, item.Key, StringComparison.Ordinal))
			{
				if (mnemonicMap.TryGetValue(mnemonic, out var mnemonicValue))
				{
					if (!string.Equals(mnemonicValue, item.Value, StringComparison.Ordinal))
					{
						mnemonicAmbiguous.Add(mnemonic);
					}
				}
				else
				{
					mnemonicMap[mnemonic] = item.Value;
				}
			}
		}
		Log("归一化索引 " + normMap.Count + " 条，歧义 " + normAmbiguous.Count + " 条；助记符索引 " + mnemonicMap.Count + " 条，歧义 " + mnemonicAmbiguous.Count + " 条");
	}

	[Obfuscation(Feature = "mutation", Exclude = false)]
	private static string StripMnemonic(string s)
	{
		if (s.IndexOf('_') < 0)
		{
			return s;
		}
		return s.Replace("_", "");
	}

	[Obfuscation(Feature = "mutation", Exclude = false)]
	private static string LookupVariant(string s)
	{
		string stripped = StripMnemonic(s);
		if (!string.Equals(stripped, s, StringComparison.Ordinal))
		{
			string direct = LookupUnadorned(stripped);
			if (direct != null)
			{
				return direct;
			}
		}
		string withoutIndex = StripIndex(stripped);
		if (!string.Equals(withoutIndex, stripped, StringComparison.Ordinal))
		{
			string direct = LookupUnadorned(withoutIndex);
			if (direct != null)
			{
				return direct;
			}
			string withoutMnemonic = StripMnemonic(withoutIndex);
			if (!string.Equals(withoutMnemonic, withoutIndex, StringComparison.Ordinal))
			{
				direct = LookupUnadorned(withoutMnemonic);
				if (direct != null)
				{
					return direct;
				}
			}
		}
		return null;
	}

	[Obfuscation(Feature = "mutation", Exclude = false)]
	private static string StripIndex(string s)
	{
		Match match = rxIndexed.Match(s);
		if (!match.Success)
		{
			return s;
		}
		return match.Groups[1].Value;
	}

	[Obfuscation(Feature = "mutation", Exclude = false)]
	private static string LookupUnadorned(string s)
	{
		if (s.Length == 0)
		{
			return null;
		}
		if (map.TryGetValue(s, out var value))
		{
			return value;
		}
		if (!mnemonicAmbiguous.Contains(s) && mnemonicMap.TryGetValue(s, out value))
		{
			return value;
		}
		string normalized = Normalize(s);
		if (normalized.Length > 0 && !normAmbiguous.Contains(normalized) && normMap.TryGetValue(normalized, out value))
		{
			return value;
		}
		return null;
	}

	[Obfuscation(Feature = "mutation", Exclude = false)]
	private static string LookupSimple(string core)
	{
		if (map.TryGetValue(core, out var value))
		{
			return value;
		}
		string text = Normalize(core);
		if (text.Length > 0 && !normAmbiguous.Contains(text) && normMap.TryGetValue(text, out value))
		{
			return value;
		}
		return null;
	}

	[Obfuscation(Feature = "mutation", Exclude = false)]
	private static string LookupSentences(string core)
	{
		string[] array = Regex.Split(core, "(?<=[.!?])\\s+");
		if (array.Length < 2)
		{
			return null;
		}
		List<string> list = new List<string>();
		foreach (string text in array)
		{
			string text2 = text.Trim();
			if (text2.Length == 0)
			{
				continue;
			}
			string text3 = LookupSimple(text2);
			if (text3 == null)
			{
				return null;
			}
			list.Add(text3);
		}
		if (list.Count < 2)
		{
			return null;
		}
		return string.Join(" ", list);
	}

	[Obfuscation(Feature = "mutation", Exclude = false)]
	private static string LookupSegment(string segment)
	{
		int i = 0;
		while (i < segment.Length && (segment[i] == ' ' || segment[i] == '\t'))
		{
			i++;
		}
		int num = segment.Length;
		while (num > i && (segment[num - 1] == ' ' || segment[num - 1] == '\t'))
		{
			num--;
		}
		string text = segment.Substring(i, num - i);
		if (text.Length == 0)
		{
			return segment;
		}
		string text2 = LookupSimple(text);
		if (text2 == null)
		{
			text2 = LookupSentences(text);
		}
		if (text2 == null)
		{
			return null;
		}
		return segment.Substring(0, i) + text2 + segment.Substring(num);
	}

	[Obfuscation(Feature = "mutation", Exclude = false)]
	private static string LookupSegments(string s)
	{
		if (s.Length < 12)
		{
			return null;
		}
		List<string> list = new List<string>();
		List<string> list2 = new List<string>();
		int num = 0;
		int num2 = 0;
		while (num2 < s.Length)
		{
			if (s[num2] == '\r' || s[num2] == '\n')
			{
				int j = num2;
				while (j < s.Length && (s[j] == '\r' || s[j] == '\n'))
				{
					j++;
				}
				list.Add(s.Substring(num, num2 - num));
				list2.Add(s.Substring(num2, j - num2));
				num2 = j;
				num = j;
			}
			else
			{
				num2++;
			}
		}
		list.Add(s.Substring(num));
		int num3 = 0;
		for (int k = 0; k < list.Count; k++)
		{
			if (list[k].Trim().Length == 0)
			{
				continue;
			}
			string text = LookupSegment(list[k]);
			if (text == null)
			{
				return null;
			}
			list[k] = text;
			num3++;
		}
		if (num3 < 1)
		{
			return null;
		}
		StringBuilder stringBuilder = new StringBuilder(s.Length + 16);
		for (int l = 0; l < list.Count; l++)
		{
			stringBuilder.Append(list[l]);
			if (l < list2.Count)
			{
				stringBuilder.Append(list2[l]);
			}
		}
		return stringBuilder.ToString();
	}

	private static void Miss(string s)
	{
		if (!DevMode || s.Length < 2 || s.Length > 400 || HasCjk(s))
		{
			return;
		}
		bool flag = false;
		bool flag2 = false;
		foreach (char c in s)
		{
			if (char.IsLetter(c))
			{
				flag = true;
			}
			else if (char.IsDigit(c))
			{
				flag2 = true;
			}
		}
		if (flag && s.IndexOf('\\') < 0 && s.IndexOf('/') < 0 && (!flag2 || s.IndexOf(' ') >= 0))
		{
			misses.Add(s.Replace("\r", " ").Replace("\n", " "));
		}
	}

	private static void WriteMisses()
	{
		try
		{
			string[] array = new string[misses.Count];
			misses.CopyTo(array);
			Array.Sort(array, StringComparer.Ordinal);
			File.WriteAllText(Path.Combine(DictDir, "untranslated.txt"), string.Join("\r\n", array), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
		}
		catch
		{
		}
	}

	[Obfuscation(Feature = "mutation", Exclude = false)]
	private static void Pass()
	{
		tipVisited.Clear();
		try
		{
			foreach (Window window in Application.Current.Windows)
			{
				Walk((DependencyObject)(object)window, 0);
				if (ticks % 4 == 0)
				{
					WalkLogical((DependencyObject)(object)window, 0);
				}
				CollectMenus((DependencyObject)(object)window, 0);
				WalkItemsTree((DependencyObject)(object)window, 0);
			}
		}
		catch
		{
		}
		try
		{
			foreach (PresentationSource currentSource in PresentationSource.CurrentSources)
			{
				DependencyObject rootVisual = (DependencyObject)(object)currentSource.RootVisual;
				if (rootVisual != null)
				{
					Walk(rootVisual, 0);
				}
			}
		}
		catch
		{
		}
	}

	[Obfuscation(Feature = "virtualization", Exclude = false)]
	private static void OnContextMenuOpened(object sender, RoutedEventArgs e)
	{
		ContextMenu contextMenu = sender as ContextMenu;
		if (contextMenu == null)
		{
			return;
		}
		TranslateMenuNow(contextMenu);
		try
		{
			((DispatcherObject)contextMenu).Dispatcher.BeginInvoke(DispatcherPriority.Background, (Action)delegate
			{
				TranslateMenuNow(contextMenu);
			});
		}
		catch
		{
		}
	}

	[Obfuscation(Feature = "virtualization", Exclude = false)]
	private static void OnSubmenuOpened(object sender, RoutedEventArgs e)
	{
		MenuItem menuItem = sender as MenuItem;
		if (menuItem != null)
		{
			TranslateMenuItems(menuItem, 0);
		}
	}

	[Obfuscation(Feature = "virtualization", Exclude = false)]
	private static void TranslateMenuNow(ContextMenu cm)
	{
		if (cm == null || !chinese)
		{
			return;
		}
		try
		{
			WalkLogical((DependencyObject)(object)cm, 0);
		}
		catch
		{
		}
		try
		{
			Walk((DependencyObject)(object)cm, 0);
		}
		catch
		{
		}
		TranslateMenuItems(cm, 0);
	}

	[Obfuscation(Feature = "virtualization", Exclude = false)]
	private static void TranslateMenuItems(ItemsControl ic, int depth)
	{
		if (ic == null || depth > 6 || !chinese)
		{
			return;
		}
		try
		{
			foreach (object item in (IEnumerable)ic.Items)
			{
				MenuItem menuItem = item as MenuItem;
				if (menuItem == null)
				{
					continue;
				}
				TranslateHeader(menuItem);
				if (menuItem.Items.Count > 0)
				{
					TranslateMenuItems(menuItem, depth + 1);
				}
			}
		}
		catch
		{
		}
	}

	[Obfuscation(Feature = "mutation", Exclude = false)]
	private static void TranslateDps(DependencyObject o)
	{
		for (int i = 0; i < props.Count; i++)
		{
			object value;
			try
			{
				value = o.GetValue(props[i]);
			}
			catch
			{
				continue;
			}
			if (!(value is string { Length: not 0 } text))
			{
				continue;
			}
			if (chinese)
			{
				string text2 = Lookup(text);
				if (text2 != null)
				{
					Remember(o, props[i], text);
					try
					{
						o.SetCurrentValue(props[i], (object)text2);
					}
					catch
					{
						continue;
					}
					hits++;
				}
				else
				{
					Miss(text);
				}
				continue;
			}
			restoreSeen++;
			if (originals.TryGetValue(o, out var value2) && value2.TryGetValue(props[i], out var value3) && !string.Equals(value3, text, StringComparison.Ordinal))
			{
				try
				{
					o.SetCurrentValue(props[i], (object)value3);
				}
				catch
				{
					continue;
				}
				restoreDone++;
				if (restoreDone < 8 || restoreDone % 5000 == 0)
				{
					Log("  还原#" + restoreDone + " " + ((object)o).GetType().Name + "." + props[i].Name + "  " + text + " -> " + value3);
				}
			}
		}
	}

	private static bool IsOwn(DependencyObject o)
	{
		if (!(o is FrameworkElement frameworkElement))
		{
			return false;
		}
		return object.Equals(frameworkElement.Tag, "GaeaZh.Own");
	}

	private static void HideUpdateButton()
	{
		try
		{
			foreach (Window window in Application.Current.Windows)
			{
				HideButtonsByLabel((DependencyObject)(object)window);
			}
		}
		catch
		{
		}
	}

	private static void HideButtonsByLabel(DependencyObject o)
	{
		if (o == null)
		{
			return;
		}
		try
		{
			if (o is Button { Visibility: not Visibility.Collapsed } button)
			{
				string text = LabelOf(button).Trim();
				if (text.Length > 0 && IsPlainUpdateLabel(text))
				{
					button.Visibility = Visibility.Collapsed;
					if (!updateButtonLogged)
					{
						updateButtonLogged = true;
						Log("已隐藏「更新」按钮，label=[" + text + "]");
					}
				}
			}
			int childrenCount = VisualTreeHelper.GetChildrenCount(o);
			for (int i = 0; i < childrenCount; i++)
			{
				HideButtonsByLabel(VisualTreeHelper.GetChild(o, i));
			}
		}
		catch
		{
		}
	}

	private static bool IsPlainUpdateLabel(string label)
	{
		if (!(label == "Update"))
		{
			return label == "更新";
		}
		return true;
	}

	private static string LabelOf(Button btn)
	{
		string text = btn.Content as string;
		if (!string.IsNullOrEmpty(text))
		{
			return text;
		}
		StringBuilder stringBuilder = new StringBuilder();
		CollectText((DependencyObject)(object)btn, stringBuilder, 0);
		return stringBuilder.ToString();
	}

	private static void CollectText(DependencyObject o, StringBuilder sb, int depth)
	{
		if (o == null || depth > 8)
		{
			return;
		}
		try
		{
			if (o is TextBlock textBlock && !string.IsNullOrEmpty(textBlock.Text))
			{
				sb.Append(textBlock.Text);
			}
			int childrenCount = VisualTreeHelper.GetChildrenCount(o);
			for (int i = 0; i < childrenCount; i++)
			{
				CollectText(VisualTreeHelper.GetChild(o, i), sb, depth + 1);
			}
		}
		catch
		{
		}
	}

	private static void HideUpdateNotice()
	{
		try
		{
			foreach (Window window in Application.Current.Windows)
			{
				HideByText((DependencyObject)(object)window, 0);
			}
		}
		catch
		{
		}
		try
		{
			foreach (PresentationSource currentSource in PresentationSource.CurrentSources)
			{
				DependencyObject rootVisual = (DependencyObject)(object)currentSource.RootVisual;
				if (rootVisual != null)
				{
					HideByText(rootVisual, 0);
				}
			}
		}
		catch
		{
		}
	}

	private static void HideByText(DependencyObject o, int depth)
	{
		if (o == null || depth > 60)
		{
			return;
		}
		try
		{
			string text = null;
			if (o is TextBlock textBlock)
			{
				text = textBlock.Text;
			}
			else if (o is ContentControl contentControl)
			{
				text = contentControl.Content as string;
			}
			switch (text)
			{
			case "有可用更新":
			case "Update Available":
			{
				DependencyObject val = o;
				DependencyObject parent = VisualTreeHelper.GetParent(o);
				for (int j = 0; j < 4; j++)
				{
					if (parent == null)
					{
						break;
					}
					if (parent is ButtonBase || parent is ListBoxItem || parent is MenuItem)
					{
						val = parent;
						break;
					}
					parent = VisualTreeHelper.GetParent(parent);
				}
				if (val is FrameworkElement { Visibility: not Visibility.Collapsed } frameworkElement)
				{
					frameworkElement.Visibility = Visibility.Collapsed;
					if (!updateNoticeLogged)
					{
						updateNoticeLogged = true;
						Log("已隐藏「有可用更新」提示，text=[" + text + "]");
					}
				}
				break;
			}
			default:
			{
				int childrenCount = VisualTreeHelper.GetChildrenCount(o);
				for (int i = 0; i < childrenCount; i++)
				{
					HideByText(VisualTreeHelper.GetChild(o, i), depth + 1);
				}
				break;
			}
			}
		}
		catch
		{
		}
	}

	[Obfuscation(Feature = "ultra", Exclude = false)]
	private static object BuildLangHeader()
	{
		StackPanel stackPanel = new StackPanel
		{
			Orientation = Orientation.Horizontal
		};
		zhText = new TextBlock
		{
			Text = "中"
		};
		sepText = new TextBlock
		{
			Text = "/",
			Foreground = IdleBrush
		};
		enText = new TextBlock
		{
			Text = "EN"
		};
		TextBlock hintText = new TextBlock
		{
			Text = "（Caps键）",
			Foreground = IdleBrush
		};
		stackPanel.Children.Add(zhText);
		stackPanel.Children.Add(sepText);
		stackPanel.Children.Add(enText);
		stackPanel.Children.Add(hintText);
		StyleLangHeader();
		return stackPanel;
	}

	[Obfuscation(Feature = "ultra", Exclude = false)]
	private static void StyleLangHeader()
	{
		if (zhText != null)
		{
			zhText.Foreground = (chinese ? ActiveBrush : IdleBrush);
			enText.Foreground = (chinese ? IdleBrush : ActiveBrush);
			zhText.FontWeight = (chinese ? FontWeights.Bold : FontWeights.Normal);
			enText.FontWeight = (chinese ? FontWeights.Normal : FontWeights.Bold);
		}
	}

	[Obfuscation(Feature = "ultra", Exclude = false)]
	private static void ToggleLanguage(string from)
	{
		DateTime now = DateTime.Now;
		if (!(from == "button") || !((now - lastToggle).TotalMilliseconds < 250.0))
		{
			lastToggle = now;
			chinese = !chinese;
			SaveLang();
			StyleLangHeader();
			Log("切换语言 -> " + (chinese ? "中文" : "英文") + "   [来自 " + from + "]");
		}
	}

	[Obfuscation(Feature = "ultra", Exclude = false)]
	private static void OpenUrl(string url)
	{
		try
		{
			Process.Start(new ProcessStartInfo(url)
			{
				UseShellExecute = true
			});
		}
		catch (Exception ex)
		{
			Log("打开链接失败: " + ex.Message);
		}
	}

	[Obfuscation(Feature = "ultra", Exclude = false)]
	private static void CreateMenuWidgets()
	{
		if (langButton == null)
		{
			brandText = new TextBlock
			{
				Text = "星空汉化",
				Foreground = BrandBrush,
				FontSize = 11.0,
				VerticalAlignment = VerticalAlignment.Center,
				Margin = new Thickness(10.0, 0.0, 10.0, 0.0)
			};
			brandLabel = new MenuItem
			{
				Header = brandText,
				Tag = "GaeaZh.Own",
				Cursor = Cursors.Hand
			};
			brandLabel.Click += delegate
			{
				OpenUrl("https://space.bilibili.com/177308205");
			};
			ToolTipService.SetToolTip((DependencyObject)(object)brandLabel, "星空汉化 · 作者 B 站主页  https://space.bilibili.com/177308205   （点击打开）");
			langButton = new MenuItem
			{
				Header = BuildLangHeader(),
				Tag = "GaeaZh.Own"
			};
			ToolTipService.SetToolTip((DependencyObject)(object)langButton, "切换界面语言 / Switch language  (Caps Lock)");
			langButton.AddHandler(UIElement.PreviewMouseLeftButtonUpEvent, (MouseButtonEventHandler)delegate
			{
				ToggleLanguage("button");
			}, handledEventsToo: true);
		}
	}

	[Obfuscation(Feature = "ultra", Exclude = false)]
	private static void EnsureMenuWidgets()
	{
		try
		{
			if (hostMenu != null && hostMenu.Items.Contains(langButton))
			{
				BindHeaderHotkey();
				return;
			}
			foreach (Window window in Application.Current.Windows)
			{
				List<Menu> list = new List<Menu>();
				CollectMenusList((DependencyObject)(object)window, list, 0);
				foreach (Menu item in list)
				{
					bool flag = false;
					foreach (object item2 in (IEnumerable)item.Items)
					{
						if (item2 is MenuItem mi)
						{
							string text = HeaderText(mi);
							if (text.IndexOf("帮助", StringComparison.Ordinal) >= 0 || text.IndexOf("Help", StringComparison.OrdinalIgnoreCase) >= 0)
							{
								flag = true;
								break;
							}
						}
					}
					if (flag)
					{
						CreateMenuWidgets();
						item.Items.Add(brandLabel);
						item.Items.Add(langButton);
						hostMenu = item;
						BindHeaderHotkey();
						Log("已把「星空汉化 / 中 EN」加入菜单栏");
						return;
					}
				}
			}
		}
		catch (Exception ex)
		{
			Log("加菜单控件失败: " + ex.Message);
		}
	}

	[Obfuscation(Feature = "ultra", Exclude = false)]
	private static void BindHeaderHotkey()
	{
		if (commandBound || hostMenu == null)
		{
			return;
		}
		Window window = Window.GetWindow((DependencyObject)(object)hostMenu);
		if (window == null)
		{
			return;
		}
		try
		{
			window.CommandBindings.Add(new CommandBinding(ToggleLangCommand, delegate
			{
				ToggleLanguage("hotkey");
			}));
			InstallCapsLockHook();
			commandBound = true;
		}
		catch (Exception ex)
		{
			Log("热键绑定失败: " + ex.Message);
		}
	}

	[Obfuscation(Feature = "ultra", Exclude = false)]
	private static void InstallCapsLockHook()
	{
		if (keyboardHook != IntPtr.Zero)
		{
			return;
		}
		try
		{
			string processName = Process.GetCurrentProcess().ProcessName;
			if (!processName.Equals("Gaea.real", StringComparison.OrdinalIgnoreCase))
			{
				return;
			}
			keyboardProc = KeyboardHookProc;
			keyboardHook = SetWindowsHookEx(WH_KEYBOARD_LL, keyboardProc, GetModuleHandleW(null), 0u);
			if (keyboardHook != IntPtr.Zero)
			{
				Log("Caps Lock 切换键已启用");
			}
			else
			{
				Log("Caps Lock 钩子安装失败，错误码 " + Marshal.GetLastWin32Error());
			}
		}
		catch (Exception ex)
		{
			Log("Caps Lock 钩子异常: " + ex.Message);
		}
	}

	private static bool IsGaeaForeground()
	{
		try
		{
			IntPtr foregroundWindow = GetForegroundWindow();
			if (foregroundWindow == IntPtr.Zero)
			{
				return false;
			}
			uint num = 0u;
			GetWindowThreadProcessId(foregroundWindow, out num);
			if (num == 0)
			{
				return false;
			}
			if (num == (uint)Process.GetCurrentProcess().Id)
			{
				return true;
			}
			using (Process process = Process.GetProcessById((int)num))
			{
				return process.ProcessName.StartsWith("Gaea", StringComparison.OrdinalIgnoreCase);
			}
		}
		catch
		{
			return false;
		}
	}

	[Obfuscation(Feature = "ultra", Exclude = false)]
	private static IntPtr KeyboardHookProc(int nCode, IntPtr wParam, IntPtr lParam)
	{
		try
		{
			if (nCode >= 0)
			{
				int num = wParam.ToInt32();
				KBDLLHOOKSTRUCT kBDLLHOOKSTRUCT = (KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(KBDLLHOOKSTRUCT));
				if (kBDLLHOOKSTRUCT.vkCode == VK_CAPITAL)
				{
					if (num == WM_KEYDOWN || num == WM_SYSKEYDOWN)
					{
						if (IsGaeaForeground())
						{
							if (!capsToggleDown)
							{
								capsToggleDown = true;
								ToggleLanguage("hotkey");
							}
							return (IntPtr)1;
						}
						capsToggleDown = false;
					}
					else if (num == WM_KEYUP || num == WM_SYSKEYUP)
					{
						if (capsToggleDown)
						{
							capsToggleDown = false;
							return (IntPtr)1;
						}
					}
				}
			}
		}
		catch
		{
		}
		return CallNextHookEx(keyboardHook, nCode, wParam, lParam);
	}

	[Obfuscation(Feature = "mutation", Exclude = false)]
	private static void Walk(DependencyObject o, int depth)
	{
		if (o == null || depth > 60 || IsOwn(o))
		{
			return;
		}
		try
		{
			TranslateDps(o);
			if (o is FrameworkElement frameworkElement)
			{
				try
				{
					object toolTip = frameworkElement.ToolTip;
					if (toolTip is DependencyObject toolTipObject && tipVisited.Add(toolTipObject))
					{
						WalkLogical(toolTipObject, depth + 1);
					}
				}
				catch
				{
				}
				try
				{
					object contextMenu = frameworkElement.ContextMenu;
					if (contextMenu is DependencyObject contextMenuObject && tipVisited.Add(contextMenuObject))
					{
						WalkLogical(contextMenuObject, depth + 1);
					}
				}
				catch
				{
				}
			}
			int childrenCount = VisualTreeHelper.GetChildrenCount(o);
			for (int i = 0; i < childrenCount; i++)
			{
				Walk(VisualTreeHelper.GetChild(o, i), depth + 1);
			}
		}
		catch
		{
		}
	}

	[Obfuscation(Feature = "mutation", Exclude = false)]
	private static void WalkLogical(DependencyObject o, int depth)
	{
		if (o == null || depth > 40 || IsOwn(o))
		{
			return;
		}
		try
		{
			TranslateDps(o);
			foreach (object child in LogicalTreeHelper.GetChildren(o))
			{
				DependencyObject val = (DependencyObject)((child is DependencyObject) ? child : null);
				if (val != null)
				{
					WalkLogical(val, depth + 1);
				}
				else if (child is string { Length: not 0 } text && chinese && !HasCjk(text))
				{
					if (map.ContainsKey(text))
					{
						hits++;
					}
					else
					{
						Miss(text);
					}
				}
			}
		}
		catch
		{
		}
	}

	private static void TryOpenOptions()
	{
		try
		{
			Type type = null;
			Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
			foreach (Assembly assembly in assemblies)
			{
				try
				{
					type = assembly.GetType("QuadSpinner.Gaea.Dialogs.OptionsWindow", throwOnError: false);
				}
				catch
				{
				}
				if (type != null)
				{
					break;
				}
			}
			if (type != null)
			{
				((Window)Activator.CreateInstance(type)).Show();
				optionsOpened = true;
				Log("已直接实例化并显示 OptionsWindow");
				return;
			}
			Log("没找到 OptionsWindow 类型，改走菜单");
		}
		catch (Exception ex)
		{
			Log("实例化 OptionsWindow 失败: " + ex.Message + " —— 改走菜单");
		}
		if (ClickMainMenu(new string[2] { "选项", "Options" }))
		{
			optionsOpened = true;
		}
		else
		{
			Log("没找到「选项」菜单项");
		}
	}

	private static void CollectMenusList(DependencyObject o, List<Menu> acc, int depth)
	{
		if (o == null || depth > 60)
		{
			return;
		}
		try
		{
			if (o is Menu item)
			{
				acc.Add(item);
			}
			int childrenCount = VisualTreeHelper.GetChildrenCount(o);
			for (int i = 0; i < childrenCount; i++)
			{
				CollectMenusList(VisualTreeHelper.GetChild(o, i), acc, depth + 1);
			}
		}
		catch
		{
		}
	}

	private static void CollectMenus(DependencyObject o, int depth)
	{
		if (o == null || depth > 60)
		{
			return;
		}
		try
		{
			if (o is Menu ic)
			{
				WalkItems(ic, 0, "Menu");
			}
			int childrenCount = VisualTreeHelper.GetChildrenCount(o);
			for (int i = 0; i < childrenCount; i++)
			{
				CollectMenus(VisualTreeHelper.GetChild(o, i), depth + 1);
			}
		}
		catch
		{
		}
	}

	private static void WalkItemsTree(DependencyObject o, int depth)
	{
		if (o == null || depth > 60)
		{
			return;
		}
		try
		{
			if (o is ContextMenu ic)
			{
				WalkItems(ic, 0, "ContextMenu");
			}
			int childrenCount = VisualTreeHelper.GetChildrenCount(o);
			for (int i = 0; i < childrenCount; i++)
			{
				WalkItemsTree(VisualTreeHelper.GetChild(o, i), depth + 1);
			}
		}
		catch
		{
		}
	}

	private static void WalkItems(ItemsControl ic, int depth, string tag)
	{
		if (ic == null || depth > 5)
		{
			return;
		}
		try
		{
			foreach (object item in (IEnumerable)ic.Items)
			{
				if (!(item is MenuItem menuItem))
				{
					if (menuLines.Count < 3000)
					{
						menuLines.Add(new string(' ', depth * 4) + "[non-MenuItem] " + ((item == null) ? "null" : (item.GetType().Name + " : " + item.ToString())));
					}
					continue;
				}
				string text = HeaderText(menuItem);
				if (menuLines.Count < 3000)
				{
					menuLines.Add(new string(' ', depth * 4) + tag + " | " + text + (string.IsNullOrEmpty(menuItem.InputGestureText) ? "" : ("   [" + menuItem.InputGestureText + "]")));
				}
				TranslateHeader(menuItem);
				if (menuItem.Items.Count > 0)
				{
					WalkItems(menuItem, depth + 1, "  -");
				}
			}
		}
		catch
		{
		}
	}

	private static string HeaderText(MenuItem mi)
	{
		object header = mi.Header;
		if (header == null)
		{
			return "";
		}
		if (header is string result)
		{
			return result;
		}
		if (header is TextBlock textBlock)
		{
			return textBlock.Text;
		}
		if (header is AccessText accessText)
		{
			return accessText.Text;
		}
		return "<" + header.GetType().Name + ">";
	}

	[Obfuscation(Feature = "virtualization", Exclude = false)]
	private static void TranslateHeader(MenuItem mi)
	{
		if (!chinese)
		{
			return;
		}
		try
		{
			object header = mi.Header;
			if (header is string text)
			{
				string text2 = Lookup(text);
				if (text2 != null)
				{
					Remember((DependencyObject)(object)mi, HeaderedItemsControl.HeaderProperty, text);
					((DependencyObject)mi).SetCurrentValue(HeaderedItemsControl.HeaderProperty, (object)text2);
					hits++;
				}
				return;
			}
			if (header is DependencyObject headerObject)
			{
				WalkLogical(headerObject, 0);
				Walk(headerObject, 0);
			}
		}
		catch
		{
		}
	}
}
