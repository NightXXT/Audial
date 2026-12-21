using System;
using YtMusic.App.Platform;
using YtMusic.Core.Localization;

namespace YtMusic.App.Views;

/// <summary>Settings, under the version: the line from audial.com.br/status ("Tudo funcionando", or what is wrong).</summary>
public sealed partial class SettingsPage
{
	/// <summary>--shots: the status line under the version.</summary>
	internal void ShowStatusForShot()
	{
		AudialStatusText.StartBringIntoView(new Microsoft.UI.Xaml.BringIntoViewOptions { VerticalAlignmentRatio = 0.5, AnimationDesired = false });
	}

	private void InitAudialStatus()
	{
		AudialStatus status = App.GetService<AudialStatus>();
		void Show()
		{
			string? line = status.Summary();
			AudialStatusText.Text = line != null ? L.F("Status: {0}.", line.TrimEnd('.')) : status.Overall != null ? L.T("Status: sem conferência recente.") : status.Unreachable ? L.T("Status: não deu para conferir agora.") : L.T("Status: conferindo…");
		}
		EventHandler changed = (_, _) => DispatcherQueue.TryEnqueue(Show);
		status.Changed += changed;
		Unloaded += delegate
		{
			status.Changed -= changed;
		};
		Show();
		_ = status.RefreshAsync(TimeSpan.FromMinutes(5));
	}
}
