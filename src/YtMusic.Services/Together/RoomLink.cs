using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using SIPSorcery.Net;

namespace YtMusic.Services.Together;

/// <summary>A TURN (or STUN) server for the rooms, with the short-lived login the Audial server hands out.</summary>
public sealed record RoomIceServer(string Url, string? Username, string? Credential);

/// <summary>A direct WebRTC data channel to one other person in the room.</summary>
internal sealed class RoomLink : IDisposable
{
	private static readonly string[] StunServers = new string[2] { "stun:stun.cloudflare.com:3478", "stun:stun.l.google.com:19302" };

	private readonly RTCPeerConnection _connection;

	private readonly Func<string, string, Task> _signal;

	private readonly List<RTCIceCandidateInit> _pendingCandidates = new List<RTCIceCandidateInit>();

	private RTCDataChannel? _channel;

	private bool _hasRemoteDescription;

	private bool _closed;

	public event Action? Opened;

	public event Action? Closed;

	public event Action<string>? Received;

	private readonly Action<string>? _log;

	public RoomLink(Func<string, string, Task> signal, IReadOnlyList<RoomIceServer>? relays = null, Action<string>? log = null)
	{
		_signal = signal;
		_log = log;
		List<RTCIceServer> servers = new List<RTCIceServer>();
		// SIPSorcery talks to one ICE server at a time, the first that answers. A TURN server answers like a STUN server
		// too (it also reports the public address), so with a relay it goes first and the plain STUN servers are the fallback.
		// "turns:" (TLS) is left out; UDP first, then TCP for networks that block UDP.
		if (relays != null)
		{
			foreach (RoomIceServer relay in relays)
			{
				if (relay.Url.StartsWith("turn:", StringComparison.OrdinalIgnoreCase) && !relay.Url.Contains("transport=tcp", StringComparison.OrdinalIgnoreCase))
				{
					servers.Add(new RTCIceServer { urls = relay.Url, username = relay.Username, credential = relay.Credential, credentialType = RTCIceCredentialType.password });
				}
			}
			foreach (RoomIceServer relay in relays)
			{
				if (relay.Url.StartsWith("turn:", StringComparison.OrdinalIgnoreCase) && relay.Url.Contains("transport=tcp", StringComparison.OrdinalIgnoreCase))
				{
					servers.Add(new RTCIceServer { urls = relay.Url, username = relay.Username, credential = relay.Credential, credentialType = RTCIceCredentialType.password });
				}
			}
		}
		foreach (string url in StunServers)
		{
			servers.Add(new RTCIceServer
			{
				urls = url
			});
		}
		_connection = new RTCPeerConnection(new RTCConfiguration
		{
			iceServers = servers
		});
		_connection.onicecandidate += OnLocalCandidate;
		_connection.onconnectionstatechange += OnConnectionState;
		_connection.ondatachannel += Attach;
	}

	/// <summary>Test only: this link shares no network address with the other side, so it can never connect.</summary>
	public bool Blind { get; init; }

	private string Shared(string sdp)
	{
		return Blind ? string.Join("\r\n", sdp.Split("\r\n").Where((string line) => !line.StartsWith("a=candidate", StringComparison.Ordinal))) : sdp;
	}

	public async Task OfferAsync()
	{
		Attach(await _connection.createDataChannel("audial"));
		RTCSessionDescriptionInit offer = _connection.createOffer();
		await _connection.setLocalDescription(offer);
		await _signal("offer", Shared(offer.sdp));
	}

	public async Task AnswerAsync(string sdp)
	{
		if (!SetRemote(RTCSdpType.offer, sdp))
		{
			return;
		}
		RTCSessionDescriptionInit answer = _connection.createAnswer();
		await _connection.setLocalDescription(answer);
		await _signal("answer", Shared(answer.sdp));
	}

	public void AcceptAnswer(string sdp)
	{
		SetRemote(RTCSdpType.answer, Shared(sdp));
	}

	public void AddCandidate(string json)
	{
		if (Blind || !RTCIceCandidateInit.TryParse(json, out var init))
		{
			return;
		}
		if (_hasRemoteDescription)
		{
			_connection.addIceCandidate(init);
		}
		else
		{
			_pendingCandidates.Add(init);
		}
	}

	public void Send(string text)
	{
		RTCDataChannel? channel = _channel;
		if (channel != null && channel.readyState == RTCDataChannelState.open)
		{
			channel.send(text);
		}
	}

	private bool SetRemote(RTCSdpType type, string sdp)
	{
		if (_connection.setRemoteDescription(new RTCSessionDescriptionInit
		{
			type = type,
			sdp = sdp
		}) != SetDescriptionResultEnum.OK)
		{
			Close();
			return false;
		}
		_hasRemoteDescription = true;
		foreach (RTCIceCandidateInit candidate in _pendingCandidates)
		{
			_connection.addIceCandidate(candidate);
		}
		_pendingCandidates.Clear();
		return true;
	}

	private void Attach(RTCDataChannel channel)
	{
		_channel = channel;
		channel.onopen += delegate
		{
			this.Opened?.Invoke();
		};
		channel.onclose += Close;
		channel.onmessage += delegate(RTCDataChannel _, DataChannelPayloadProtocols _, byte[] data)
		{
			this.Received?.Invoke(Encoding.UTF8.GetString(data));
		};
		if (channel.readyState == RTCDataChannelState.open)
		{
			this.Opened?.Invoke();
		}
	}

	private void OnLocalCandidate(RTCIceCandidate candidate)
	{
		if (candidate != null)
		{
			// only the kind and the address family go to the diagnostics log, never the address itself
			string family = System.Net.IPAddress.TryParse(candidate.address, out System.Net.IPAddress? ip) && ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6 ? "IPv6" : "IPv4";
			_log?.Invoke("Room ice local " + candidate.type + " " + family);
			if (!Blind)
			{
				_ = _signal("ice", candidate.toJSON());
			}
		}
	}

	private void OnConnectionState(RTCPeerConnectionState state)
	{
		_log?.Invoke("Room link " + state);
		if (state == RTCPeerConnectionState.failed || state == RTCPeerConnectionState.closed)
		{
			Close();
		}
	}

	private void Close()
	{
		if (!_closed)
		{
			_closed = true;
			this.Closed?.Invoke();
		}
	}

	public void Dispose()
	{
		_closed = true;
		_connection.onicecandidate -= OnLocalCandidate;
		_connection.onconnectionstatechange -= OnConnectionState;
		try
		{
			_connection.close();
		}
		catch (Exception ex) when (!(ex is OutOfMemoryException))
		{
		}
	}
}
