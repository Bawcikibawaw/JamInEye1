using System;
using System.Threading.Tasks;
using FishNet.Managing;
using FishNet.Transporting.UTP;
using Unity.Networking.Transport.Relay;
using Unity.Services.Authentication;
using Unity.Services.Core;
using Unity.Services.Relay;
using Unity.Services.Relay.Models;
using UnityEngine;

/// <summary>
/// Part B Listen Server + Unity Relay Join Code helper (+5 Bonus Points).
/// Allows Host and Guest on completely different Wi-Fi / home routers / mobile networks
/// to connect using a 6-character Unity Relay join code without port forwarding.
/// </summary>
public static class RelayLink
{
    public static string LastError { get; private set; } = string.Empty;

    private static string BuildUniqueProfileName()
    {
        try
        {
            int pid = System.Diagnostics.Process.GetCurrentProcess().Id;
            return $"p_{pid}";
        }
        catch
        {
            return $"p_{Guid.NewGuid().ToString("N").Substring(0, 8)}";
        }
    }

    private static async Task SignInAsync()
    {
        if (UnityServices.State == ServicesInitializationState.Uninitialized)
        {
            InitializationOptions options = new InitializationOptions();
            options.SetProfile(BuildUniqueProfileName());
            await UnityServices.InitializeAsync(options);
        }

        if (!AuthenticationService.Instance.IsSignedIn)
        {
            await AuthenticationService.Instance.SignInAnonymouslyAsync();
        }
    }

    public static UnityTransport GetUnityTransport(NetworkManager nm)
    {
        if (nm == null || nm.TransportManager == null) return null;
        UnityTransport utp = nm.TransportManager.Transport as UnityTransport;
        if (utp == null) utp = nm.GetComponent<UnityTransport>();
        return utp;
    }

    public static bool ConfigureDirectLan(NetworkManager nm, string address, ushort port, bool asHost)
    {
        UnityTransport utp = GetUnityTransport(nm);
        if (utp == null) return false;

        if (asHost)
            utp.SetConnectionData("127.0.0.1", port, "0.0.0.0");
        else
            utp.SetConnectionData(address, port);

        return true;
    }

    public static async Task<string> StartHostViaRelayAsync(NetworkManager nm, int maxConnections = 4)
    {
        LastError = string.Empty;
        try
        {
            UnityTransport utp = GetUnityTransport(nm);
            if (utp == null)
            {
                LastError = "UnityTransport component missing on NetworkManager! Run menu 1c in Unity.";
                Debug.LogError($"[Relay] {LastError}");
                return string.Empty;
            }

            await SignInAsync();

            Allocation alloc = await RelayService.Instance.CreateAllocationAsync(maxConnections);
            string code = await RelayService.Instance.GetJoinCodeAsync(alloc.AllocationId);

            RelayServerData serverData = AllocationUtils.ToRelayServerData(alloc, "dtls");
            utp.SetRelayServerData(serverData);

            nm.ServerManager.StartConnection();
            nm.ClientManager.StartConnection();

            Debug.Log($"[Relay] Listen Host started! Join Code: {code}");
            return code;
        }
        catch (Exception e)
        {
            LastError = e.Message;
            Debug.LogError($"[Relay] Host failed: {e}");
            return string.Empty;
        }
    }

    public static async Task<bool> JoinViaRelayAsync(NetworkManager nm, string joinCode)
    {
        LastError = string.Empty;
        try
        {
            if (string.IsNullOrWhiteSpace(joinCode))
            {
                LastError = "Please enter a Join Code first.";
                return false;
            }

            UnityTransport utp = GetUnityTransport(nm);
            if (utp == null)
            {
                LastError = "UnityTransport component missing on NetworkManager! Run menu 1c in Unity.";
                Debug.LogError($"[Relay] {LastError}");
                return false;
            }

            await SignInAsync();

            string cleanCode = joinCode.Trim().ToUpperInvariant();
            JoinAllocation alloc = await RelayService.Instance.JoinAllocationAsync(cleanCode);

            RelayServerData serverData = AllocationUtils.ToRelayServerData(alloc, "dtls");
            utp.SetRelayServerData(serverData);

            nm.ClientManager.StartConnection();
            Debug.Log($"[Relay] Joining Host with code: {cleanCode}");
            return true;
        }
        catch (Exception e)
        {
            LastError = e.Message;
            Debug.LogError($"[Relay] Join failed: {e}");
            return false;
        }
    }
}
