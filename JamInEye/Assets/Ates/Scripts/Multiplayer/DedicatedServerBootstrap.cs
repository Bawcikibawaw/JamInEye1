using System;
using System.Net;
using System.Net.Sockets;
using FishNet;
using FishNet.Connection;
using FishNet.Managing;
using FishNet.Transporting;
using FishNet.Transporting.Bayou;
using FishNet.Transporting.Multipass;
using FishNet.Transporting.Tugboat;
using UnityEngine;

/// <summary>
/// Part A (Dedicated Server) bootstrap.
/// Automatically starts the server in headless/dedicated server builds or when launched with -server,
/// without spawning any local player on the server.
/// </summary>
public class DedicatedServerBootstrap : MonoBehaviour
{
    [Header("Server Settings")]
    public ushort defaultPort = 7770;
    public bool autoStartInBatchModeOrServer = false; // False on Listen branch (Host starts from HUD)

    private NetworkManager _nm;

    private void Awake()
    {
        Application.runInBackground = true;
#if UNITY_IOS || UNITY_ANDROID
        Application.targetFrameRate = 60;
#endif
    }

    private void Start()
    {
        _nm = InstanceFinder.NetworkManager;
        if (_nm == null)
        {
            Debug.LogError("[DedicatedServer] NetworkManager not found!");
            return;
        }

        _nm.ServerManager.OnServerConnectionState += OnServerState;
        _nm.ServerManager.OnRemoteConnectionState += OnRemoteState;
        _nm.ClientManager.OnClientConnectionState += OnClientState;

        ushort port = ReadPortFromArgs(defaultPort);
        bool preferBayou = PlayerPrefs.GetInt("JamInEye_UseBayouTcp", 0) == 1;
        ConfigureMultipassClientTransport(_nm, preferBayou);
        if (_nm.TransportManager != null && _nm.TransportManager.Transport != null)
        {
            _nm.TransportManager.Transport.SetPort(port);
        }

        if (autoStartInBatchModeOrServer && ShouldAutoStartDedicatedServer())
        {
            Debug.Log($"[DedicatedServer] Auto-starting dedicated server on 0.0.0.0:{port} (UDP Tugboat + WS Bayou)...");
            _nm.ServerManager.StartConnection();
        }
    }

    public static void ConfigureMultipassClientTransport(NetworkManager nm, bool useBayouTcp = false)
    {
        if (nm == null || nm.TransportManager == null) return;
        Multipass mp = nm.TransportManager.Transport as Multipass;
        if (mp == null) return;

#if UNITY_WEBGL && !UNITY_EDITOR
        mp.SetClientTransport<Bayou>();
#else
        if (useBayouTcp)
            mp.SetClientTransport<Bayou>();
        else
            mp.SetClientTransport<Tugboat>();
#endif
    }

    private void OnDestroy()
    {
        if (_nm == null) return;
        if (_nm.ServerManager != null)
        {
            _nm.ServerManager.OnServerConnectionState -= OnServerState;
            _nm.ServerManager.OnRemoteConnectionState -= OnRemoteState;
        }
        if (_nm.ClientManager != null)
        {
            _nm.ClientManager.OnClientConnectionState -= OnClientState;
        }
    }

    private void OnServerState(ServerConnectionStateArgs args)
    {
        ushort port = _nm.TransportManager != null && _nm.TransportManager.Transport != null
            ? _nm.TransportManager.Transport.GetPort()
            : defaultPort;
        string tName = GetTransportName(args.TransportIndex);
        Debug.Log($"[DedicatedServer] Server state ({tName}): {args.ConnectionState} (LAN IP: {GetLocalIPv4()}:{port})");
    }

    private string GetTransportName(int index)
    {
        if (_nm != null && _nm.TransportManager != null && _nm.TransportManager.Transport is Multipass mp)
        {
            if (index >= 0 && index < mp.Transports.Count && mp.Transports[index] != null)
                return mp.Transports[index].GetType().Name;
        }
        return $"Transport#{index}";
    }

    private void OnRemoteState(NetworkConnection conn, RemoteConnectionStateArgs args)
    {
        int count = _nm.ServerManager.Clients.Count;
        Debug.Log($"[DedicatedServer] Client {conn.ClientId} {args.ConnectionState}. Connected clients: {count}");
    }

    private void OnClientState(ClientConnectionStateArgs args)
    {
        Debug.Log($"[Client] Connection state: {args.ConnectionState}");
    }

    public static bool ShouldAutoStartDedicatedServer()
    {
#if UNITY_SERVER && !UNITY_EDITOR
        return true;
#else
        if (Application.isBatchMode)
            return true;

        string[] args = Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length; i++)
        {
            if (string.Equals(args[i], "-server", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(args[i], "--server", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
#endif
    }

    private static ushort ReadPortFromArgs(ushort fallback)
    {
        string[] args = Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], "-port", StringComparison.OrdinalIgnoreCase) &&
                ushort.TryParse(args[i + 1], out ushort parsed))
            {
                return parsed;
            }
        }
        return fallback;
    }

    public static string GetLocalIPv4()
    {
        try
        {
            using Socket socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, 0);
            socket.Connect("8.8.8.8", 65530);
            if (socket.LocalEndPoint is IPEndPoint endPoint)
                return endPoint.Address.ToString();
        }
        catch
        {
            // Fallback to DNS host lookup
        }

        try
        {
            IPHostEntry host = Dns.GetHostEntry(Dns.GetHostName());
            foreach (IPAddress ip in host.AddressList)
            {
                if (ip.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(ip))
                    return ip.ToString();
            }
        }
        catch
        {
            // Ignore
        }

        return "127.0.0.1";
    }
}
