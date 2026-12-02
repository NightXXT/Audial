using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace YtMusic.App.Platform.Lighting;

/// <summary>
/// SteelSeries GG / Engine through GameSense, its local HTTP API (address in ProgramData\SteelSeries\SteelSeries
/// Engine 3\coreProps.json): per-key keyboards get the whole 22×6 picture, mice and headsets one colour. Works with
/// Audial in the background. GG shows "Audial" under Engine › Apps, where the user can turn it off.
/// </summary>
internal sealed class SteelSeriesBackend : ILightBackend
{
	private const string Game = "AUDIAL";

	private const string Event = "MUSIC";

	private sealed class Keyboard : LightSurface
	{
		private readonly SteelSeriesBackend _owner;

		public Keyboard(SteelSeriesBackend owner)
			: base("Teclado SteelSeries", GridLayout(6, 22).X, GridLayout(6, 22).Y)
		{
			_owner = owner;
		}

		protected override TimeSpan Interval => TimeSpan.FromMilliseconds(100);

		protected override void Send()
		{
			_owner.SendFrame();
		}
	}

	/// <summary>Mouse and headset: one colour each, taken from the middle of the picture; sent along with the keyboard frame.</summary>
	private sealed class Accessory : LightSurface
	{
		public Accessory(string name)
			: base(name, new float[1] { 0.5f }, new float[1] { 0.5f })
		{
		}

		protected override void Send()
		{
		}
	}

	private readonly HttpClient _http = new HttpClient
	{
		Timeout = TimeSpan.FromSeconds(3)
	};

	private string? _address;

	private Keyboard? _keyboard;

	private Accessory? _mouse;

	private Accessory? _headset;

	private int _sending;

	private int _value;

	private IReadOnlyList<LightSurface> _surfaces = Array.Empty<LightSurface>();

	public string Name => "SteelSeries GG";

	public IReadOnlyList<LightSurface> Surfaces => _surfaces;

	public event EventHandler? Changed;

	public void Start()
	{
		if (_address != null)
		{
			return;
		}
		// AUDIAL_GAMESENSE_PROPS points a test run at a fake GG
		string props = Environment.GetEnvironmentVariable("AUDIAL_GAMESENSE_PROPS") is { Length: > 0 } test ? test : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "SteelSeries", "SteelSeries Engine 3", "coreProps.json");
		if (!File.Exists(props))
		{
			return;
		}
		_ = Task.Run(() => ConnectAsync(props));
	}

	private async Task ConnectAsync(string props)
	{
		try
		{
			using JsonDocument doc = JsonDocument.Parse(await File.ReadAllTextAsync(props));
			string address = doc.RootElement.GetProperty("address").GetString() ?? "";
			if (address.Length == 0)
			{
				return;
			}
			string root = "http://" + address;
			await PostAsync(root + "/game_metadata", new { game = Game, game_display_name = "Audial", developer = "Audial", deinitialize_timer_length_ms = 60000 });
			object context(string device, string zone, string key) => new Dictionary<string, object>
			{
				["device-type"] = device,
				["zone"] = zone,
				["mode"] = "context-color",
				["context-frame-key"] = key
			};
			await PostAsync(root + "/bind_game_event", new Dictionary<string, object>
			{
				["game"] = Game,
				["event"] = Event,
				["value_optional"] = true,
				["handlers"] = new object[4]
				{
					new Dictionary<string, object> { ["device-type"] = "rgb-per-key-zones", ["mode"] = "bitmap" },
					context("mouse", "wheel", "mouse-color"),
					context("mouse", "logo", "mouse-color"),
					context("headset", "earcups", "headset-color")
				}
			});
			_address = root;
			_keyboard = new Keyboard(this);
			_mouse = new Accessory("Mouse SteelSeries");
			_headset = new Accessory("Headset SteelSeries");
			_surfaces = new LightSurface[3] { _keyboard, _mouse, _headset };
			App.Diagnose("SteelSeries GameSense: connected at " + address);
			Changed?.Invoke(this, EventArgs.Empty);
		}
		catch (Exception ex) when (!(ex is OutOfMemoryException))
		{
			App.Diagnose("SteelSeries GameSense unavailable: " + ex.Message);
		}
	}

	private async Task PostAsync(string url, object body)
	{
		using StringContent content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
		using HttpResponseMessage response = await _http.PostAsync(url, content);
		response.EnsureSuccessStatusCode();
	}

	/// <summary>Called on the render thread; skips the frame while the previous one is still on its way.</summary>
	private void SendFrame()
	{
		string? root = _address;
		Keyboard? keyboard = _keyboard;
		if (root == null || keyboard == null || Interlocked.Exchange(ref _sending, 1) == 1)
		{
			return;
		}
		int[][] bitmap = new int[keyboard.Colors.Length][];
		for (int i = 0; i < bitmap.Length; i++)
		{
			bitmap[i] = new int[3] { keyboard.Colors[i].R, keyboard.Colors[i].G, keyboard.Colors[i].B };
		}
		static object rgb(Windows.UI.Color c) => new { red = (int)c.R, green = (int)c.G, blue = (int)c.B };
		Dictionary<string, object> frame = new Dictionary<string, object>
		{
			["bitmap"] = bitmap,
			["mouse-color"] = rgb(_mouse?.Colors[0] ?? default),
			["headset-color"] = rgb(_headset?.Colors[0] ?? default)
		};
		_value = (_value + 1) % 100;
		object body = new { game = Game, @event = Event, data = new { value = _value, frame } };
		_ = Task.Run(async () =>
		{
			try
			{
				await PostAsync(root + "/game_event", body);
			}
			catch (Exception ex) when (!(ex is OutOfMemoryException))
			{
			}
			finally
			{
				Interlocked.Exchange(ref _sending, 0);
			}
		});
	}

	public void Dispose()
	{
		string? root = _address;
		_address = null;
		_surfaces = Array.Empty<LightSurface>();
		if (root != null)
		{
			// gives the lights back to GG right away instead of after the timeout
			_ = Task.Run(async () =>
			{
				try
				{
					await PostAsync(root + "/stop_game", new { game = Game });
				}
				catch (Exception ex) when (!(ex is OutOfMemoryException))
				{
				}
			});
		}
	}
}
