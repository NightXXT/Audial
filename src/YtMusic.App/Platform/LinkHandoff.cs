using System;
using System.IO;
using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using YtMusic.Services;

namespace YtMusic.App.Platform;

/// <summary>
/// audial:// links (the "Juntar-se" page of the site). Windows opens a new copy of the app for each link; when Audial
/// is already open, that copy hands the link to it through a pipe and closes, so the room opens in the window the
/// person already has (a second copy on the same data would fight over the session, the overlay and the media keys).
/// The pipe is per user and per data folder, so a test copy with its own folder never takes the real one's links.
/// </summary>
internal static class LinkHandoff
{
	private const int LinkLimit = 512;

	private static bool _listening;

	private static string PipeName
	{
		get
		{
			byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(Environment.UserName + "|" + AppPaths.DataDirectory.ToLowerInvariant()));
			return "Audial-link-" + Convert.ToHexString(hash).Substring(0, 16);
		}
	}

	/// <summary>Sent by a second copy opened without a link: the open window just comes to the front.</summary>
	public const string ShowMessage = "audial:show";

	private static System.Threading.Mutex? _instance;

	/// <summary>
	/// True for the first Audial on this user and data folder. A second copy (a double click while the first one is
	/// still opening, a shortcut while it sits in the tray) gets false and only hands its link, or "show", to the first.
	/// A mutex and not only the pipe: two copies started together both find no pipe yet. Kept for the app's lifetime.
	/// </summary>
	public static bool ClaimInstance()
	{
		try
		{
			_instance = new System.Threading.Mutex(true, "Local\\" + PipeName.Replace("link", "instance"), out bool created);
			if (!created)
			{
				try
				{
					// the other copy closed or crashed without releasing it: this one takes over
					created = _instance.WaitOne(0);
				}
				catch (System.Threading.AbandonedMutexException)
				{
					created = true;
				}
			}
			return created;
		}
		catch (Exception ex) when (ex is UnauthorizedAccessException || ex is IOException || ex is System.Threading.WaitHandleCannotBeOpenedException)
		{
			return true; // cannot tell: better two copies than none
		}
	}

	/// <summary>Hands <paramref name="message"/> to the first copy, waiting a few seconds for it to start listening.</summary>
	public static bool HandToFirst(string message)
	{
		for (int i = 0; i < 20; i++)
		{
			if (TrySendToRunning(message))
			{
				return true;
			}
			System.Threading.Thread.Sleep(250);
		}
		return false;
	}

	/// <summary>The link after --link on the command line (how the installer registers audial://), or null.</summary>
	public static string? FromArgs()
	{
		string[] args = Environment.GetCommandLineArgs();
		for (int i = 0; i + 1 < args.Length; i++)
		{
			if (args[i] == "--link")
			{
				string link = args[i + 1];
				return link.Length <= LinkLimit && link.StartsWith("audial:", StringComparison.OrdinalIgnoreCase) ? link : null;
			}
		}
		return null;
	}

	/// <summary>Gives the link to the Audial already open. False when there is none (this copy carries on).</summary>
	public static bool TrySendToRunning(string link)
	{
		try
		{
			using NamedPipeClientStream client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly);
			client.Connect(400);
			byte[] bytes = Encoding.UTF8.GetBytes(link);
			client.Write(bytes, 0, bytes.Length);
			client.Flush();
			return true;
		}
		catch (Exception ex) when (ex is TimeoutException || ex is IOException || ex is UnauthorizedAccessException)
		{
			return false;
		}
	}

	/// <summary>Takes links from later copies for as long as the app runs. <paramref name="onLink"/> runs off the UI thread.</summary>
	public static void Listen(Action<string> onLink)
	{
		if (_listening)
		{
			return;
		}
		_listening = true;
		_ = Task.Run(async delegate
		{
			while (true)
			{
				try
				{
					using NamedPipeServerStream server = new NamedPipeServerStream(PipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
					await server.WaitForConnectionAsync();
					byte[] buffer = new byte[LinkLimit];
					int total = 0;
					int read;
					while (total < buffer.Length && (read = await server.ReadAsync(buffer.AsMemory(total, buffer.Length - total))) > 0)
					{
						total += read;
					}
					string link = Encoding.UTF8.GetString(buffer, 0, total);
					if (link.StartsWith("audial:", StringComparison.OrdinalIgnoreCase))
					{
						onLink(link);
					}
				}
				catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
				{
					// another copy already listens on this name (a second Audial on the same data): leave it to that one
					await Task.Delay(TimeSpan.FromSeconds(5.0));
				}
			}
		});
	}
}
