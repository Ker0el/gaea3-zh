using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

public static class NativeDialogWatcher
{
	private delegate bool EnumProc(nint hWnd, nint lParam);

	public static Action<string> Log = delegate
	{
	};

	public static string DumpPath = "";

	private static readonly HashSet<nint> seen = new HashSet<nint>();

	private static readonly StringBuilder children = new StringBuilder();

	private static bool started = false;

	private static readonly EnumProc topLevelCb = OnTopLevel;

	private static readonly EnumProc childCb = OnChild;

	private static string NL => "\r\n";

	[DllImport("user32.dll")]
	private static extern bool EnumWindows(EnumProc cb, nint lParam);

	[DllImport("user32.dll")]
	private static extern bool EnumChildWindows(nint parent, EnumProc cb, nint lParam);

	[DllImport("user32.dll")]
	private static extern uint GetWindowThreadProcessId(nint hWnd, out uint pid);

	[DllImport("user32.dll")]
	private static extern bool IsWindowVisible(nint hWnd);

	[DllImport("user32.dll")]
	private static extern int GetDlgCtrlID(nint hWnd);

	[DllImport("user32.dll")]
	private static extern nint GetParent(nint hWnd);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern int GetClassName(nint hWnd, StringBuilder sb, int max);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern int GetWindowTextW(nint hWnd, StringBuilder sb, int max);

	public static void Start()
	{
		if (!started)
		{
			started = true;
			Thread thread = new Thread(Loop);
			thread.IsBackground = true;
			thread.Name = "GaeaZh.NativeWindowWatch";
			thread.Start();
			Log("原生窗口探测器已启动（只读，独立线程）");
		}
	}

	private static void Loop()
	{
		while (true)
		{
			try
			{
				Scan();
			}
			catch (Exception ex)
			{
				Log("探测器出错: " + ex.Message);
			}
			Thread.Sleep(200);
		}
	}

	private static void Scan()
	{
		EnumWindows(topLevelCb, IntPtr.Zero);
	}

	private static bool OnTopLevel(nint h, nint l)
	{
		GetWindowThreadProcessId(h, out var pid);
		if (pid != (uint)Process.GetCurrentProcess().Id)
		{
			return true;
		}
		if (!IsWindowVisible(h))
		{
			return true;
		}
		if (seen.Contains(h))
		{
			return true;
		}
		seen.Add(h);
		Dump(h);
		return true;
	}

	private static void Dump(nint h)
	{
		string text = ClassOf(h);
		string text2 = TextOf(h);
		children.Length = 0;
		EnumChildWindows(h, childCb, IntPtr.Zero);
		string contents = "=== 新顶层窗口 ===" + NL + "  hwnd   : " + (IntPtr)h + NL + "  类名   : " + text + NL + "  标题   : [" + text2 + "]" + NL + "  子控件 :" + NL + children.ToString() + "=== 结束 ===" + NL;
		Log("发现新窗口 类名=" + text + " 标题=[" + text2 + "]（详情见 native-windows.txt）");
		try
		{
			if (DumpPath.Length > 0)
			{
				File.AppendAllText(DumpPath, contents, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
			}
		}
		catch
		{
		}
	}

	private static bool OnChild(nint c, nint l)
	{
		children.Append("    " + ClassOf(c) + "  id=" + GetDlgCtrlID(c) + "  [" + TextOf(c) + "]" + NL);
		return true;
	}

	private static string ClassOf(nint h)
	{
		StringBuilder stringBuilder = new StringBuilder(256);
		GetClassName(h, stringBuilder, stringBuilder.Capacity);
		return stringBuilder.ToString();
	}

	private static string TextOf(nint h)
	{
		StringBuilder stringBuilder = new StringBuilder(4096);
		int num = GetWindowTextW(h, stringBuilder, stringBuilder.Capacity);
		if (num <= 0)
		{
			return "";
		}
		if (num > stringBuilder.Length)
		{
			num = stringBuilder.Length;
		}
		return stringBuilder.ToString(0, num);
	}
}
