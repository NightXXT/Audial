using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using YtMusic.Core.Abstractions;
using YtMusic.Core.Models;
using YtMusic.Presentation.ViewModels;

namespace YtMusic.App.Platform;

/// <summary>
/// --ui-lag-test (with AUDIAL_DIAGNOSTICS and --music-public): how smooth the window stays. A 15 ms timer on the UI
/// thread notes every gap longer than it should be while music plays on Home, while Home scrolls, on Tocando agora,
/// while the window is resized step by step, and while the app scrolls a playlist. Logs "UILAG phase …" lines.
/// </summary>
internal static class UiLagTest
{
	public static async Task RunAsync(string query, Action<string> navigate, Func<UIElement?> root, AppWindow window)
	{
		PlayerViewModel vm = App.GetService<PlayerViewModel>();
		IPlayer player = vm.Playback.Player;
		try
		{
			Track[] tracks = (await App.GetService<ILibraryProvider>().SearchAsync(query, SearchKind.Tracks, CancellationToken.None)).Tracks.Take(5).ToArray();
			await vm.Playback.PlayQueueAsync(tracks, 0);
			DateTime deadline = DateTime.UtcNow.AddSeconds(40);
			while (!(player.State == PlayerState.Playing && player.Position.TotalSeconds > 2.0) && DateTime.UtcNow < deadline)
			{
				await Task.Delay(250);
			}
			navigate("home");
			await Task.Delay(4000);
			await ProbeAsync("home-idle", () => Task.Delay(8000));
			await ProbeAsync("home-scroll", () => ScrollAsync(root));
			navigate("playing");
			await Task.Delay(3000);
			await ProbeAsync("nowplaying-idle", () => Task.Delay(8000));
			await ProbeAsync("nowplaying-resize", () => ResizeAsync(window));
			navigate("home");
			await Task.Delay(3000);
			await ProbeAsync("home-resize", () => ResizeAsync(window));
			navigate("queue");
			await Task.Delay(3000);
			await ProbeAsync("queue-scroll", () => ScrollAsync(root));
			await player.PauseAsync();
			App.Diagnose("UILAG TEST PASS");
		}
		catch (Exception ex)
		{
			await player.PauseAsync();
			App.Diagnose("UILAG TEST FAIL " + ex.GetType().Name + " " + ex.Message);
		}
	}

	/// <summary>
	/// --cpu-probe: CPU with the window visible, paused and playing, after hiding what AUDIAL_TEST_HIDE lists
	/// (x:Names in the main window, "PlayerBar", or "Mica" for no backdrop) to find what keeps the window drawing.
	/// </summary>
	public static async Task RunCpuAsync(string query, Window window, FrameworkElement root)
	{
		PlayerViewModel vm = App.GetService<PlayerViewModel>();
		IPlayer player = vm.Playback.Player;
		string hide = Environment.GetEnvironmentVariable("AUDIAL_TEST_HIDE") ?? "";
		foreach (string name in hide.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
		{
			if (name == "Mica")
			{
				window.SystemBackdrop = null;
			}
			else if (name == "PlayerBar")
			{
				if (Find<Controls.PlayerBar>(root, _ => true) is Controls.PlayerBar bar)
				{
					bar.Visibility = Visibility.Collapsed;
				}
			}
			else if (root.FindName(name) is UIElement element)
			{
				element.Visibility = Visibility.Collapsed;
			}
		}
		Track[] tracks = (await App.GetService<ILibraryProvider>().SearchAsync(query, SearchKind.Tracks, CancellationToken.None)).Tracks.Take(3).ToArray();
		await vm.Playback.PlayQueueAsync(tracks, 0);
		DateTime deadline = DateTime.UtcNow.AddSeconds(40);
		while (!(player.State == PlayerState.Playing && player.Position.TotalSeconds > 2.0) && DateTime.UtcNow < deadline)
		{
			await Task.Delay(250);
		}
		int settle = int.TryParse(Environment.GetEnvironmentVariable("AUDIAL_TEST_SETTLE"), out int s) ? s : 3;
		for (int i = 0; i < settle; i += 10)
		{
			await CpuAsync($"settling {i}s");
		}
		await CpuAsync("playing [" + hide + "]");
		if (window.AppWindow.Presenter is OverlappedPresenter presenter)
		{
			presenter.Minimize();
			await Task.Delay(1500);
			await CpuAsync("playing minimized");
			presenter.Restore();
			await Task.Delay(1500);
			await CpuAsync("playing restored");
		}
		await player.PauseAsync();
		await Task.Delay(3000);
		await CpuAsync("paused [" + hide + "]");
		App.Diagnose("CPUPROBE DONE");
	}

	private static async Task CpuAsync(string phase)
	{
		using Process self = Process.GetCurrentProcess();
		TimeSpan cpu0 = self.TotalProcessorTime;
		Stopwatch wall = Stopwatch.StartNew();
		await Task.Delay(10000);
		self.Refresh();
		App.Diagnose($"CPUPROBE {phase} core={(self.TotalProcessorTime - cpu0).TotalMilliseconds / wall.Elapsed.TotalMilliseconds * 100.0:0}%");
	}

	private static async Task ProbeAsync(string phase, Func<Task> during)
	{
		DispatcherQueue queue = DispatcherQueue.GetForCurrentThread();
		List<double> gaps = new List<double>();
		Stopwatch clock = Stopwatch.StartNew();
		double last = 0;
		DispatcherQueueTimer timer = queue.CreateTimer();
		timer.Interval = TimeSpan.FromMilliseconds(15);
		timer.Tick += delegate
		{
			double now = clock.Elapsed.TotalMilliseconds;
			gaps.Add(now - last);
			last = now;
		};
		using Process self = Process.GetCurrentProcess();
		TimeSpan cpu0 = self.TotalProcessorTime;
		timer.Start();
		await during();
		timer.Stop();
		self.Refresh();
		double seconds = clock.Elapsed.TotalSeconds;
		double core = (self.TotalProcessorTime - cpu0).TotalMilliseconds / clock.Elapsed.TotalMilliseconds * 100.0;
		gaps.Sort();
		double p95 = gaps.Count == 0 ? 0 : gaps[(int)(gaps.Count * 0.95)];
		App.Diagnose($"UILAG {phase} ticks={gaps.Count / seconds:0}/s p95={p95:0}ms max={(gaps.Count == 0 ? 0 : gaps[^1]):0}ms over50={gaps.Count(g => g > 50)} over100={gaps.Count(g => g > 100)} core={core:0}%");
	}

	private static async Task ScrollAsync(Func<UIElement?> root)
	{
		ScrollViewer? scroller = Find<ScrollViewer>(root(), s => s.ScrollableHeight > 400);
		if (scroller == null)
		{
			App.Diagnose("UILAG no scrollable view");
			await Task.Delay(4000);
			return;
		}
		double max = scroller.ScrollableHeight;
		for (int pass = 0; pass < 2; pass++)
		{
			for (int i = 0; i <= 60; i++)
			{
				double t = i / 60.0;
				scroller.ChangeView(null, (pass == 0 ? t : 1 - t) * max, null, disableAnimation: true);
				await Task.Delay(33);
			}
		}
	}

	private static async Task ResizeAsync(AppWindow window)
	{
		SizeInt32 size = window.Size;
		for (int i = 0; i <= 40; i++)
		{
			double t = Math.Sin(i / 40.0 * Math.PI);
			window.Resize(new SizeInt32((int)(size.Width - 360 * t), (int)(size.Height - 200 * t)));
			await Task.Delay(40);
		}
		window.Resize(size);
	}

	private static T? Find<T>(DependencyObject? node, Func<T, bool> ok) where T : DependencyObject
	{
		if (node == null)
		{
			return null;
		}
		if (node is T hit && ok(hit))
		{
			return hit;
		}
		int n = VisualTreeHelper.GetChildrenCount(node);
		for (int i = 0; i < n; i++)
		{
			T? found = Find(VisualTreeHelper.GetChild(node, i), ok);
			if (found != null)
			{
				return found;
			}
		}
		return null;
	}
}
