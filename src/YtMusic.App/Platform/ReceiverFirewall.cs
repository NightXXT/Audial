using System;
using System.Collections;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace YtMusic.App.Platform;

/// <summary>
/// The phone finds the receiver on the local network (SSDP on UDP 1900, then the DIAL description over HTTP), which
/// the Windows firewall blocks for node.exe until there is an allow rule: without it the cast button never shows the
/// PC (the TV code still works, it goes through the Google servers). The installer is per user and cannot add rules,
/// so the Devices page offers a one-click fix that asks Windows for permission (UAC) and adds a rule for that
/// node.exe only.
/// </summary>
internal static class ReceiverFirewall
{
	internal enum State { Allowed, Blocked, Unknown }

	// test hook: AUDIAL_TEST_FIREWALL_PROGRAM checks another program's rules (to see the reading work against real rules)
	internal static string NodePath => Environment.GetEnvironmentVariable("AUDIAL_TEST_FIREWALL_PROGRAM") is { Length: > 0 } test && Environment.GetEnvironmentVariable("AUDIAL_DIAGNOSTICS") is { Length: > 0 }
		? test
		: Path.Combine(AppContext.BaseDirectory, "receiver", "node.exe");

	/// <summary>Reads the firewall rules (no admin needed) and says whether node.exe may receive on the current network.</summary>
	internal static State Check()
	{
		try
		{
			Type? type = Type.GetTypeFromProgID("HNetCfg.FwPolicy2");
			if (type == null)
			{
				return State.Unknown;
			}
			object policy = Activator.CreateInstance(type)!;
			try
			{
				if (!(bool)Get(policy, "FirewallEnabled", Get(policy, "CurrentProfileTypes")))
				{
					return State.Allowed;
				}
			}
			catch (Exception ex) when (ex is COMException || ex is System.Reflection.TargetInvocationException || ex is InvalidCastException)
			{
			}
			int current = Convert.ToInt32(Get(policy, "CurrentProfileTypes"));
			string node = Path.GetFullPath(NodePath);
			int covered = 0; // the networks the allow rules cover: all the current ones must be (Wi-Fi is often "public")
			object rules = Get(policy, "Rules");
			foreach (object rule in (IEnumerable)rules)
			{
				try
				{
					if (Get(rule, "ApplicationName") is not string app || !string.Equals(Path.GetFullPath(app), node, StringComparison.OrdinalIgnoreCase))
					{
						continue;
					}
					int profiles = Convert.ToInt32(Get(rule, "Profiles"));
					if (!(bool)Get(rule, "Enabled") || Convert.ToInt32(Get(rule, "Direction")) != 1 || (profiles & current) == 0)
					{
						continue;
					}
					if (Convert.ToInt32(Get(rule, "Action")) == 0)
					{
						return State.Blocked; // a block rule (a dismissed Windows prompt leaves one) wins over any allow
					}
					covered |= profiles;
				}
				catch (Exception ex) when (ex is COMException || ex is System.Reflection.TargetInvocationException || ex is ArgumentException || ex is InvalidCastException || ex is NotSupportedException)
				{
				}
				finally
				{
					Marshal.ReleaseComObject(rule);
				}
			}
			return (covered & current) == current ? State.Allowed : State.Blocked;
		}
		catch (Exception ex) when (ex is COMException || ex is System.Reflection.TargetInvocationException || ex is InvalidCastException || ex is UnauthorizedAccessException || ex is NotSupportedException)
		{
			App.Diagnose("Receiver firewall check failed: " + ex.GetType().Name);
			return State.Unknown;
		}
	}

	/// <summary>
	/// Replaces any rule for this node.exe with one allow rule (private and public networks: the receiver only listens
	/// while it is on). Windows asks for permission first; false when the person said no or it did not work.
	/// </summary>
	internal static async Task<bool> AllowAsync()
	{
		string node = Path.GetFullPath(NodePath);
		if (node.Contains('"'))
		{
			return false;
		}
		string commands = $"netsh advfirewall firewall delete rule name=all program=\"{node}\" & "
			+ $"netsh advfirewall firewall add rule name=\"Audial - controle pelo celular\" dir=in action=allow program=\"{node}\" enable=yes profile=private,public";
		try
		{
			using Process? process = Process.Start(new ProcessStartInfo("cmd.exe", "/c " + commands)
			{
				UseShellExecute = true,
				Verb = "runas",
				WindowStyle = ProcessWindowStyle.Hidden
			});
			if (process == null)
			{
				return false;
			}
			await process.WaitForExitAsync();
		}
		catch (Win32Exception)
		{
			return false; // 1223: the permission prompt was cancelled
		}
		bool ok = await Task.Run(Check) == State.Allowed;
		App.Diagnose("Receiver firewall rule added: " + ok);
		return ok;
	}

	private static object Get(object target, string property, params object[] args)
	{
		return target.GetType().InvokeMember(property, System.Reflection.BindingFlags.GetProperty, null, target, args.Length == 0 ? null : args)!;
	}
}
