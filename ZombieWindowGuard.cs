using System;
using System.Diagnostics;
using System.Reflection;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using System.Text;
using System.Threading;

/// <summary>
/// 修复 Gaea 2.3.1 的健壮性缺陷：
/// ViewportArea.LaunchViewport() 经 ManagedWinapi(mwinapi.dll) 的
/// SystemWindow.FilterToplevelWindows 遍历所有顶层窗口查找 Unity 窗口，
/// predicate 会访问 SystemWindow.Process。系统里若存在"进程已退出/卡死但窗口仍有效"
/// 的僵尸进程，Process.GetProcessById 会抛 ArgumentException("not running")，
/// 异常中断整个遍历 -> mw 永远 null -> 视口不附着 -> StartAnimations 不执行 -> 工作区空白。
/// 这里给 SystemWindow.Process 打 Prefix：查询失败返回当前进程占位，
/// 使 predicate 恒不匹配而遍历继续，免疫僵尸窗口。
/// </summary>
internal static class ZombieWindowGuard
{
	internal static Action<string> Log = delegate { };

	private const string WindowTypeName = "ManagedWinapi.Windows.SystemWindow";

	private static readonly object Gate = new object();
	private static bool patched;
	private static bool loggedNoType;
	private static bool loggedNoGetter;
	private static bool loggedNoHarmony;

	private static readonly Process Self = Process.GetCurrentProcess();

	[DllImport("user32.dll", SetLastError = true)]
	private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

	/// <summary>mwinapi.dll 的程序集名是 mwinapi，命名空间才是 ManagedWinapi。</summary>
	private static bool IsTargetAssembly(string name)
	{
		return name == "mwinapi" || name == "ManagedWinapi";
	}

	internal static void Start()
	{
		try
		{
			AppDomain.CurrentDomain.AssemblyLoad += OnAssemblyLoad;
			Thread t = new Thread(PollLoop);
			t.IsBackground = true;
			t.Name = "GaeaZh.ZombieGuard";
			t.Start();
		}
		catch (Exception ex)
		{
			SafeLog("僵尸窗口防护启动失败: " + ex.GetType().Name + " " + ex.Message);
		}
	}

	private static void SafeLog(string s)
	{
		try { Log(s); } catch { }
	}

	private static void OnAssemblyLoad(object sender, AssemblyLoadEventArgs e)
	{
		try
		{
			Assembly a = e.LoadedAssembly;
			if (a != null && IsTargetAssembly(a.GetName().Name)) TryPatch();
		}
		catch { }
	}

	private static void PollLoop()
	{
		for (int i = 0; i < 1200; i++)
		{
			lock (Gate) { if (patched) return; }
			try { TryPatch(); } catch { }
			Thread.Sleep(100);
		}
	}

	private static Type ResolveWindowType(Assembly asm)
	{
		try
		{
			Type t = asm.GetType(WindowTypeName, false);
			if (t != null) return t;
		}
		catch (Exception ex)
		{
			SafeLog("GetType 异常: " + ex.GetType().Name + " " + ex.Message);
		}
		try
		{
			foreach (Type t in asm.GetTypes())
			{
				if (t != null && t.FullName == WindowTypeName) return t;
			}
		}
		catch (ReflectionTypeLoadException rtle)
		{
			int n = rtle.LoaderExceptions == null ? 0 : rtle.LoaderExceptions.Length;
			SafeLog("GetTypes 部分失败，loader 异常数=" + n);
			if (rtle.Types != null)
			{
				foreach (Type t in rtle.Types)
				{
					if (t != null && t.FullName == WindowTypeName) return t;
				}
			}
		}
		catch (Exception ex)
		{
			SafeLog("GetTypes 异常: " + ex.GetType().Name + " " + ex.Message);
		}
		return null;
	}

	private static Assembly FindHarmony()
	{
		foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
		{
			try { if (a.GetName().Name == "0Harmony") return a; } catch { }
		}
		try
		{
			string dir = Path.GetDirectoryName(typeof(ZombieWindowGuard).Assembly.Location);
			if (!string.IsNullOrEmpty(dir))
			{
				string cand = Path.Combine(dir, "0Harmony.dll");
				if (File.Exists(cand)) return AssemblyLoadContext.Default.LoadFromAssemblyPath(cand);
			}
		}
		catch { }
		try
		{
			string cand2 = Path.Combine(AppContext.BaseDirectory, "0Harmony.dll");
			if (File.Exists(cand2)) return AssemblyLoadContext.Default.LoadFromAssemblyPath(cand2);
		}
		catch { }
		try { return Assembly.Load(new AssemblyName("0Harmony")); } catch { }
		return null;
	}

	private static void TryPatch()
	{
		lock (Gate)
		{
			if (patched) return;

			Assembly asm = null;
			foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
			{
				if (IsTargetAssembly(a.GetName().Name)) { asm = a; break; }
			}
			if (asm == null) return;

			Type windowType = ResolveWindowType(asm);
			if (windowType == null)
			{
				if (!loggedNoType) { loggedNoType = true; SafeLog("僵尸防护: 未解析到 " + WindowTypeName); }
				return;
			}

			PropertyInfo prop = windowType.GetProperty("Process", BindingFlags.Public | BindingFlags.Instance);
			MethodInfo getter = prop == null ? null : prop.GetGetMethod(true);
			if (getter == null)
			{
				if (!loggedNoGetter) { loggedNoGetter = true; SafeLog("僵尸防护: 未找到 Process getter"); }
				return;
			}

			Assembly harmonyAsm = FindHarmony();
			if (harmonyAsm == null)
			{
				if (!loggedNoHarmony) { loggedNoHarmony = true; SafeLog("僵尸防护: 未找到 0Harmony.dll，跳过"); }
				return;
			}
			try
			{
				// 通过反射调用 Harmony（不保留编译期程序集引用，避免 VMProtect 保护后的程序集在
				// 启动钩子阶段被运行时提前解析 0Harmony 而失败）
				Type harmonyType = harmonyAsm.GetType("HarmonyLib.Harmony");
				Type methodType = harmonyAsm.GetType("HarmonyLib.HarmonyMethod");
				if (harmonyType == null || methodType == null) { patched = true; SafeLog("僵尸防护: 0Harmony 类型缺失"); return; }
				MethodInfo prefix = typeof(ZombieWindowGuard).GetMethod("Prefix", BindingFlags.Static | BindingFlags.Public);
				ConstructorInfo hmCtor = methodType.GetConstructor(new Type[] { typeof(MethodInfo) });
				object harmony = Activator.CreateInstance(harmonyType, new object[] { "GaeaZh.ZombieWindowGuard" });
				object hm = hmCtor.Invoke(new object[] { prefix });
				MethodInfo patchMethod = harmonyType.GetMethod("Patch", new Type[] { typeof(MethodBase), methodType, methodType, methodType, methodType });
				if (patchMethod == null) { patched = true; SafeLog("僵尸防护: Harmony.Patch 签名不匹配"); return; }
				patchMethod.Invoke(harmony, new object[] { getter, hm, null, null, null });
				patched = true;
				SafeLog("僵尸窗口防护已启用（SystemWindow.Process）");
			}
			catch (Exception ex)
			{
				patched = true;
				SafeLog("僵尸窗口防护启用失败: " + ex.GetType().Name + " " + ex.Message);
			}
		}
	}

	public static bool Prefix(object __instance, ref Process __result)
	{
		try
		{
			object hwndObj = __instance.GetType()
				.GetProperty("HWnd", BindingFlags.Public | BindingFlags.Instance)
				.GetValue(__instance);
			IntPtr hwnd = (IntPtr)hwndObj;
			uint pid;
			GetWindowThreadProcessId(hwnd, out pid);
			__result = Process.GetProcessById((int)pid);
		}
		catch
		{
			// 僵尸窗口：返回自身占位，让调用方 predicate 不匹配但遍历继续
			__result = Self;
		}
		return false;
	}
}
