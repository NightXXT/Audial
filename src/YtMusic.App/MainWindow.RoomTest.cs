using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using YtMusic.Core.Abstractions;
using YtMusic.Core.Models;
using YtMusic.Core.Playback;
using YtMusic.Services.Together;

namespace YtMusic.App;

/// <summary>
/// `--room-test` (with --music-public and AUDIAL_DIAGNOSTICS): two copies test "Dar controle" in a listening room.
/// AUDIAL_ROOM_ROLE=host creates a room, logs "ROOM CODE x" and gives control to the first guest that joins.
/// AUDIAL_ROOM_ROLE=guest joins AUDIAL_ROOM_CODE, tries to skip without control (must be refused), then, once given
/// control, asks the host to play a search result list, skip, seek and pause. Each side logs "ROOM ..." lines.
/// </summary>
public sealed partial class MainWindow
{
	private async Task RunRoomTestAsync()
	{
		ListenRoom room = App.GetService<ListenRoom>();
		PlaybackCoordinator playback = App.GetService<PlaybackCoordinator>();
		string role = Environment.GetEnvironmentVariable("AUDIAL_ROOM_ROLE") ?? "";
		string? lastNotice = null;
		room.Changed += delegate
		{
			if (room.Notice != null && room.Notice != lastNotice)
			{
				lastNotice = room.Notice;
				App.Diagnose("ROOM NOTICE " + room.Notice);
			}
		};
		try
		{
			if (role == "host")
			{
				// AUDIAL_ROOM_ASK=1: the room asks before letting in (as with "Juntar-se" on Discord); the test lets the first one in
				bool ask = Environment.GetEnvironmentVariable("AUDIAL_ROOM_ASK") == "1";
				room.AskBeforeJoin = ask;
				room.Create("Anfitrião");
				App.Diagnose("ROOM CODE " + room.Code);
				if (ask)
				{
					for (int i = 0; i < 120 && room.Knocking.Count == 0; i++)
					{
						await Task.Delay(500);
					}
					RoomKnock? knock = room.Knocking.FirstOrDefault();
					if (knock == null)
					{
						App.Diagnose("ROOM TEST FAIL nobody knocked");
						return;
					}
					App.Diagnose($"ROOM knock from {knock.Name}; guests before admit = {room.Guests.Count}");
					await Task.Delay(2000);
					room.Admit(knock.Id, accept: true);
				}
				for (int i = 0; i < 120 && room.Guests.Count == 0; i++)
				{
					await Task.Delay(500);
				}
				RoomGuest? guest = room.Guests.FirstOrDefault();
				if (guest == null)
				{
					App.Diagnose("ROOM TEST FAIL no guest joined");
					return;
				}
				App.Diagnose("ROOM guest joined: " + guest.Name);
				await Task.Delay(4000); // the guest first tries without control
				room.SetControl(guest.Id, allowed: true);
				App.Diagnose($"ROOM control given; members ctl = {string.Join(",", room.MemberControl)}");
				for (int i = 0; i < 70; i++)
				{
					await Task.Delay(500);
					string now = playback.CurrentTrack?.Title ?? "-";
					if (i % 4 == 0)
					{
						App.Diagnose($"ROOM host now: '{now}' state {playback.Player.State} pos {playback.Player.Position.TotalSeconds:F1}");
					}
				}
				App.Diagnose("ROOM TEST HOST DONE");
			}
			else
			{
				string code = Environment.GetEnvironmentVariable("AUDIAL_ROOM_CODE") ?? "";
				// AUDIAL_ROOM_BLOCK_FIRST=1: the guest's own call fails on purpose, so the host has to call back
				room.SimulateBlockedFirstTry = Environment.GetEnvironmentVariable("AUDIAL_ROOM_BLOCK_FIRST") == "1";
				bool ok = await room.JoinAsync(code, "Convidado Teste");
				App.Diagnose("ROOM joined " + ok + " " + (room.Notice ?? ""));
				if (!ok)
				{
					App.Diagnose("ROOM TEST FAIL join");
					return;
				}
				await Task.Delay(1500);
				await playback.NextAsync(); // no control yet: must be refused with a note
				App.Diagnose("ROOM guest tried next without control; has control = " + room.HasControl);
				for (int i = 0; i < 40 && !room.HasControl; i++)
				{
					await Task.Delay(500);
				}
				App.Diagnose("ROOM guest has control = " + room.HasControl + "; members ctl = " + string.Join(",", room.MemberControl));
				if (!room.HasControl)
				{
					App.Diagnose("ROOM TEST FAIL no control");
					return;
				}
				Track[] tracks = (await App.GetService<ILibraryProvider>().SearchAsync("Alok", SearchKind.Tracks, CancellationToken.None)).Tracks.Take(4).ToArray();
				await playback.PlayQueueAsync(tracks, 1);
				App.Diagnose($"ROOM guest asked to play '{tracks[1].Title}' (+{tracks.Length - 2} more)");
				await Task.Delay(9000);
				await playback.NextAsync();
				App.Diagnose("ROOM guest asked next");
				await Task.Delay(7000);
				await playback.SeekAsync(TimeSpan.FromSeconds(40.0));
				App.Diagnose("ROOM guest asked seek 40");
				await Task.Delay(4000);
				await playback.TogglePlayPauseAsync();
				App.Diagnose("ROOM guest asked toggle");
				await Task.Delay(4000);
				App.Diagnose($"ROOM guest now: '{playback.CurrentTrack?.Title}' state {playback.Player.State}");
				App.Diagnose("ROOM TEST GUEST DONE");
			}
		}
		catch (Exception ex)
		{
			App.Diagnose("ROOM TEST FAIL " + ex);
		}
	}
}
