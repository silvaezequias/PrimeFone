using System.Net;
using System.Net.Sockets;
using SIPSorcery.Net;
using SIPSorcery.SIP;
using SIPSorcery.SIP.App;
using SIPSorceryMedia.Abstractions;

namespace PrimeFone.Services;

public enum RegState { Offline, Connecting, Online, Failed }
public enum CallState { Idle, Dialing, RemoteRinging, Incoming, Connected }

/// <summary>
/// One Nvoip extension: registration over SIP/TCP (IPv4 only) and one call at a time,
/// audio in G.711 (PCMA / PCMU).
/// Every call gets a fresh SIPUserAgent: a call that does not close cleanly
/// (e.g. the remote side hangs up during a state change) can never block the next one.
/// </summary>
public sealed class SipPhone : IDisposable
{
    public const string Domain = "app.nvoip.com.br";
    public const int Port = 5060;
    const int RegisterExpiry = 300;

    readonly AppSettings _settings;
    readonly object _gate = new();
    SIPTransport? _transport;
    SIPRegistrationUserAgent? _registration;
    SIPUserAgent? _ua;
    SIPEndPoint? _proxy;
    IPAddress? _localIp;
    string _user = "", _password = "", _displayName = "";

    RTPSession? _rtp;
    AudioEngine? _audio;
    SIPServerUserAgent? _incoming;
    bool _useAlaw = true;
    bool _gotRemoteAudio;
    readonly Tones _tones = new();

    CallRecord? _current;
    DateTime? _connectedAt;

    public RegState Registration { get; private set; } = RegState.Offline;
    public CallState Call { get; private set; } = CallState.Idle;
    public string? RemoteNumber => _current?.Number;
    public string? RemoteName => _current?.Name;
    public DateTime? ConnectedAt => _connectedAt;

    /// <summary>Incoming calls are refused (busy), except the panel's click-to-call.</summary>
    public bool DoNotDisturb { get; set; }
    /// <summary>Every incoming call is answered after a short ring.</summary>
    public bool AutoAnswerAll { get; set; }

    public event Action<RegState, string>? RegistrationChanged;
    public event Action<CallState>? CallChanged;
    /// <summary>A call ended: the text explains why, for the user.</summary>
    public event Action<string>? CallEnded;
    /// <summary>An incoming call was refused because of Do Not Disturb.</summary>
    public event Action<string>? CallBlocked;

    public SipPhone(AppSettings settings) => _settings = settings;

    // ---------- registration ----------

    public async Task StartAsync(string user, string password, string displayName)
    {
        Stop();
        _user = user.Trim();
        _password = password;
        _displayName = string.IsNullOrWhiteSpace(displayName) ? _user : displayName.Trim();
        SetReg(RegState.Connecting, "Conectando…");

        try
        {
            // Nvoip also publishes an IPv6 address; most office networks cannot reach it,
            // so the phone only ever talks IPv4.
            var addresses = await Dns.GetHostAddressesAsync(Domain);
            var ip = addresses.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork)
                     ?? throw new Exception("Servidor da Nvoip não encontrado (sem endereço IPv4).");
            _proxy = new SIPEndPoint(SIPProtocolsEnum.tcp, ip, Port);
            _localIp = LocalIpFor(ip);

            SIPConstants.SipUserAgentVersionString = "PrimeFone/" + typeof(SipPhone).Assembly.GetName().Version?.ToString(3);
            _transport = new SIPTransport();
            _transport.AddSIPChannel(new SIPTCPChannel(new IPEndPoint(IPAddress.Any, 0)));
            _transport.SIPTransportRequestReceived += OnRequest;
            _transport.SIPRequestOutTraceEvent += (l, r, m) => Log.Write($">>> {r}\r\n{Redact(m.ToString())}");
            _transport.SIPResponseInTraceEvent += (l, r, m) => Log.Write($"<<< {r}\r\n{Redact(m.ToString())}");
            _transport.SIPRequestInTraceEvent += (l, r, m) => Log.Write($"<<< {r}\r\n{Redact(m.ToString())}");
            _transport.SIPResponseOutTraceEvent += (l, r, m) => Log.Write($">>> {r}\r\n{Redact(m.ToString())}");

            var aor = SIPURI.ParseSIPURIRelaxed($"sip:{_user}@{Domain}");
            _registration = new SIPRegistrationUserAgent(
                _transport, _proxy, aor, _user, _password, null, Domain,
                new SIPURI(aor.Scheme, IPAddress.Any, 0) { User = _user }, RegisterExpiry, null);
            _registration.RegistrationSuccessful += (uri, resp) => SetReg(RegState.Online, "Online");
            _registration.RegistrationTemporaryFailure += (uri, resp, err) =>
                SetReg(RegState.Connecting, Describe(resp, err, "Reconectando…"));
            _registration.RegistrationFailed += (uri, resp, err) =>
                SetReg(RegState.Failed, Describe(resp, err, "Falha no login"));
            _registration.Start();

            RenewUserAgent();
        }
        catch (Exception ex)
        {
            Log.Write("start failed: " + ex);
            SetReg(RegState.Failed, ex.Message);
        }
    }

    public void Stop()
    {
        try { HangUp(); } catch { }
        RetireUserAgent(_ua);
        _ua = null;
        try { _registration?.Stop(); } catch { }
        try { _transport?.Shutdown(); } catch { }
        _registration = null;
        _transport = null;
        if (Registration != RegState.Offline) SetReg(RegState.Offline, "Desconectado");
    }

    Task OnRequest(SIPEndPoint local, SIPEndPoint remote, SIPRequest req)
    {
        // Keep-alives and voicemail notices outside a call: answer 200 OK so the server
        // keeps the extension online.
        if (req.Method == SIPMethodsEnum.OPTIONS || req.Method == SIPMethodsEnum.NOTIFY)
        {
            var ok = SIPResponse.GetResponse(req, SIPResponseStatusCodesEnum.Ok, null);
            return _transport?.SendResponseAsync(ok) ?? Task.CompletedTask;
        }
        return Task.CompletedTask;
    }

    // ---------- user agent lifecycle ----------

    /// <summary>Replaces the user agent with a fresh one that listens for the next call.</summary>
    void RenewUserAgent()
    {
        if (_transport is null) return;
        SIPUserAgent? old;
        SIPUserAgent ua;
        lock (_gate)
        {
            old = _ua;
            ua = new SIPUserAgent(_transport, _proxy);
            _ua = ua;
        }
        ua.OnIncomingCall += (u, req) => { if (u == _ua) OnIncomingCall(u, req); };
        ua.ClientCallTrying += (uac, resp) => { if (ua == _ua) SetCall(CallState.Dialing); };
        ua.ClientCallRinging += (uac, resp) => { if (ua == _ua) OnRemoteRinging(); };
        ua.ClientCallAnswered += (uac, resp) => { if (ua == _ua) OnConnected(); };
        ua.ClientCallFailed += (uac, err, resp) => { if (ua == _ua) FinishCall(DescribeCallFailure(resp, err)); };
        ua.ServerCallCancelled += (uas, req) => { if (ua == _ua) FinishCall("Chamada perdida", missed: true); };
        ua.OnCallHungup += dialog => { if (ua == _ua) FinishCall("Chamada encerrada"); };
        RetireUserAgent(old);
    }

    static void RetireUserAgent(SIPUserAgent? old)
    {
        if (old is null) return;
        try
        {
            if (old.IsCallActive && !old.IsHangingUp) old.Hangup();
            else if (old.IsCalling || old.IsRinging) old.Cancel();
        }
        catch (Exception ex) { Log.Write("retire: " + ex.Message); }
        try { old.Close(); } catch { }
        // Keep it alive a little so it can still answer retransmitted BYEs.
        _ = Task.Delay(TimeSpan.FromSeconds(32)).ContinueWith(_ => { try { old.Dispose(); } catch { } });
    }

    // ---------- calls ----------

    public async Task DialAsync(string number)
    {
        if (_transport is null || Registration != RegState.Online || Call != CallState.Idle) return;
        number = Normalize(number);
        if (number.Length == 0) return;

        if (_ua is null || _ua.IsCallActive || _ua.IsCalling || _ua.IsRinging || _ua.IsHangingUp)
            RenewUserAgent();
        var ua = _ua!;

        _current = new CallRecord { Number = number, Direction = CallDirection.Outgoing, Start = DateTime.Now };
        _connectedAt = null;
        SetCall(CallState.Dialing);

        var rtp = CreateMedia();
        var from = $"\"{_displayName}\" <sip:{_user}@{Domain}>";
        var descriptor = new SIPCallDescriptor(_user, _password, $"sip:{number}@{Domain}", from,
            null, null, null, null, SIPCallDirection.Out, SDP.SDP_MIME_CONTENTTYPE, null, null);

        bool answered;
        try { answered = await ua.Call(descriptor, rtp); }
        catch (Exception ex)
        {
            Log.Write("dial failed: " + ex);
            if (ua == _ua) FinishCall("Não foi possível ligar");
            return;
        }
        if (ua == _ua && !answered && Call != CallState.Idle) FinishCall("Não atendida");
    }

    void OnIncomingCall(SIPUserAgent ua, SIPRequest req)
    {
        var number = req.Header.From?.FromURI?.User ?? "Desconhecido";
        var name = req.Header.From?.FromName;
        bool fromPanel = _settings.IsAutoAnswer(number, name);

        if (Call != CallState.Idle)
        {
            Refuse(ua, req, number, name, "Ocupado");
            return;
        }
        if (DoNotDisturb && !fromPanel)
        {
            Refuse(ua, req, number, name, "Não perturbe");
            CallBlocked?.Invoke(number);
            return;
        }

        var uas = ua.AcceptCall(req);
        _incoming = uas;
        _current = new CallRecord { Number = number, Name = name, Direction = CallDirection.Incoming, Start = DateTime.Now };
        _connectedAt = null;

        if (fromPanel)
        {
            _ = AnswerAsync();
            return;
        }

        try { uas.Progress(SIPResponseStatusCodesEnum.Ringing, null, null, null, null); } catch { }
        _tones.PlayRingtone(_settings.OutputDevice);
        SetCall(CallState.Incoming);

        if (AutoAnswerAll)
        {
            // Ring briefly so the user notices, then pick up.
            _ = Task.Delay(1500).ContinueWith(async _ =>
            {
                if (_incoming == uas && Call == CallState.Incoming) await AnswerAsync();
            });
        }
    }

    static void Refuse(SIPUserAgent ua, SIPRequest req, string number, string? name, string reason)
    {
        try { ua.AcceptCall(req).Reject(SIPResponseStatusCodesEnum.BusyHere, null, null); } catch { }
        CallHistory.Add(new CallRecord { Number = number, Name = name, Direction = CallDirection.Missed, Start = DateTime.Now, Result = reason });
    }

    public async Task AnswerAsync()
    {
        var ua = _ua;
        var uas = _incoming;
        if (ua is null || uas is null) return;
        _incoming = null;
        _tones.Stop();
        var rtp = CreateMedia();
        bool ok;
        try { ok = await ua.Answer(uas, rtp, _localIp); }
        catch (Exception ex) { Log.Write("answer failed: " + ex); ok = false; }
        if (ua != _ua) return;
        if (ok) OnConnected();
        else FinishCall("Não foi possível atender");
    }

    public void Reject()
    {
        _tones.Stop();
        var uas = _incoming;
        if (uas is null) return;
        _incoming = null;
        try { uas.Reject(SIPResponseStatusCodesEnum.BusyHere, null, null); } catch { }
        FinishCall("Recusada", missed: true);
    }

    public void HangUp()
    {
        _tones.Stop();
        if (_incoming is not null) { Reject(); return; }
        if (Call == CallState.Idle) return;
        // FinishCall retires the user agent, which sends BYE or CANCEL as needed.
        FinishCall("Chamada encerrada");
    }

    public bool Muted
    {
        get => _audio?.Muted ?? false;
        set { if (_audio is not null) _audio.Muted = value; }
    }

    public void SendDtmf(char key)
    {
        byte? code = key switch
        {
            >= '0' and <= '9' => (byte)(key - '0'),
            '*' => 10,
            '#' => 11,
            _ => null,
        };
        if (code is byte c && _ua is not null && Call == CallState.Connected)
            _ = _ua.SendDtmf(c);
    }

    // ---------- media ----------

    RTPSession CreateMedia()
    {
        CloseMedia();
        _gotRemoteAudio = false;
        var rtp = new RTPSession(false, false, false, _localIp);
        var track = new MediaStreamTrack(new List<AudioFormat>
        {
            new(SDPWellKnownMediaFormatsEnum.PCMA),
            new(SDPWellKnownMediaFormatsEnum.PCMU),
        }, MediaStreamStatusEnum.SendRecv);
        rtp.addTrack(track);
        rtp.AcceptRtpFromAny = true;
        rtp.OnAudioFormatsNegotiated += formats =>
        {
            var f = formats.FirstOrDefault();
            _useAlaw = f.Codec != AudioCodecsEnum.PCMU;
            Log.Write($"codec: {f.FormatName}");
        };
        rtp.OnRtpPacketReceived += (ep, media, pkt) =>
        {
            if (media != SDPMediaTypesEnum.audio || rtp != _rtp) return;
            int pt = pkt.Header.PayloadType;
            if (pt != 0 && pt != 8) return; // DTMF events etc.
            if (!_gotRemoteAudio)
            {
                _gotRemoteAudio = true;
                _tones.Stop(); // early media replaces our local ringback
            }
            _audio?.Play(AudioEngine.Decode(pkt.Payload, pt == 8));
        };
        _rtp = rtp;
        return rtp;
    }

    void StartAudio()
    {
        if (_audio is not null || _rtp is null) return;
        var rtp = _rtp;
        var audio = new AudioEngine(_settings.InputDevice, _settings.OutputDevice);
        audio.FrameCaptured += frame =>
        {
            if (rtp.IsClosed) return;
            try { rtp.SendAudio(AudioEngine.FrameSamples, AudioEngine.Encode(frame, _useAlaw)); } catch { }
        };
        _audio = audio;
        try { audio.Start(); }
        catch (Exception ex) { Log.Write("audio: " + ex); }
    }

    void CloseMedia()
    {
        _audio?.Dispose();
        _audio = null;
        try { if (_rtp is { IsClosed: false }) _rtp.Close("bye"); } catch { }
        _rtp = null;
    }

    // ---------- state ----------

    void OnRemoteRinging()
    {
        SetCall(CallState.RemoteRinging);
        // 183 usually carries the provider's own ringback; play ours only if none arrives.
        StartAudio();
        if (!_gotRemoteAudio) _tones.PlayRingback(_settings.OutputDevice);
    }

    void OnConnected()
    {
        _tones.Stop();
        _connectedAt = DateTime.Now;
        StartAudio();
        SetCall(CallState.Connected);
    }

    void FinishCall(string reason, bool missed = false)
    {
        CallRecord? record;
        lock (_gate)
        {
            if (Call == CallState.Idle && _current is null) return;
            record = _current;
            _current = null;
        }

        _tones.Stop();
        CloseMedia();
        _incoming = null;

        if (record is not null)
        {
            if (_connectedAt is DateTime t) record.DurationSeconds = (int)(DateTime.Now - t).TotalSeconds;
            if (missed || (record.Direction == CallDirection.Incoming && _connectedAt is null))
                record.Direction = CallDirection.Missed;
            record.Result = reason;
            CallHistory.Add(record);
        }
        _connectedAt = null;

        // Fresh user agent for the next call; the old one sends BYE/CANCEL if still needed.
        RenewUserAgent();

        SetCall(CallState.Idle);
        CallEnded?.Invoke(reason);
    }

    void SetReg(RegState s, string text)
    {
        Registration = s;
        Log.Write($"registration: {s} {text}");
        RegistrationChanged?.Invoke(s, text);
    }

    void SetCall(CallState s)
    {
        if (Call == s) return;
        Call = s;
        Log.Write($"call: {s}");
        CallChanged?.Invoke(s);
    }

    // ---------- helpers ----------

    static string Normalize(string number) => new(number.Where(c => char.IsDigit(c) || c == '*' || c == '#').ToArray());

    static IPAddress LocalIpFor(IPAddress remote)
    {
        using var s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        s.Connect(remote, Port);
        return ((IPEndPoint)s.LocalEndPoint!).Address;
    }

    static string Describe(SIPResponse? resp, string? err, string fallback) => resp?.StatusCode switch
    {
        401 or 403 or 407 => "Ramal ou senha incorretos",
        404 => "Ramal não encontrado",
        null when !string.IsNullOrEmpty(err) => err.Contains("timed out", StringComparison.OrdinalIgnoreCase)
            ? "Sem resposta do servidor" : fallback,
        _ => fallback,
    };

    static string DescribeCallFailure(SIPResponse? resp, string? err) => resp?.StatusCode switch
    {
        480 => "Indisponível — o ramal está entre os 4 ativos da assinatura?",
        486 or 600 => "Ocupado",
        404 or 484 => "Número inválido — confira o DDD e o 55",
        403 => "Ligação não permitida para este ramal",
        487 => "Cancelada",
        408 => "Sem resposta",
        503 => "Serviço indisponível",
        _ => string.IsNullOrEmpty(err) ? "Falha na ligação" : $"Falha: {err}",
    };

    static string Redact(string sipMessage) =>
        System.Text.RegularExpressions.Regex.Replace(sipMessage, "response=\"[^\"]*\"", "response=\"***\"");

    public void Dispose()
    {
        Stop();
        _tones.Dispose();
    }
}
