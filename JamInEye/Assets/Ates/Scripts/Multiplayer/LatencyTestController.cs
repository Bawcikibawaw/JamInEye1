using FishNet;
using FishNet.Managing;
using FishNet.Managing.Transporting;
using UnityEngine;

/// <summary>
/// Controls FishNet's built-in LatencySimulator for the required 150 ms latency test
/// and exposes live Round-Trip Time (RTT) to the cross-platform HUD.
/// Works in Unity Editor and Development Builds (PC, Android, iOS).
/// </summary>
public class LatencyTestController : MonoBehaviour
{
    public static LatencyTestController Instance { get; private set; }

    [Header("Latency Test Settings")]
    public long testRttMs = 150;
    public KeyCode toggleKey = KeyCode.L;

    public bool IsSimulatedLatencyEnabled { get; private set; }

    private void Awake()
    {
        Instance = this;
    }

    private void OnDestroy()
    {
        if (Instance == this)
            Instance = null;
    }

    private void Update()
    {
        if (Input.GetKeyDown(toggleKey))
        {
            ToggleSimulatedLatency();
        }
    }

    public void ToggleSimulatedLatency()
    {
        SetSimulatedLatency(!IsSimulatedLatencyEnabled, testRttMs);
    }

    public void SetSimulatedLatency(bool enabled, long targetRttMs = 150)
    {
        NetworkManager nm = InstanceFinder.NetworkManager;
        if (nm == null || nm.TransportManager == null) return;

        LatencySimulator sim = nm.TransportManager.LatencySimulator;
        if (sim == null) return;

        IsSimulatedLatencyEnabled = enabled;

        // FishNet's LatencySimulator doubles latency when acting as a Host (server + client in one process).
        bool isHost = nm.ServerManager.Started && nm.ClientManager.Started;
        long simMs = enabled ? (isHost ? targetRttMs / 2 : targetRttMs) : 0;

        sim.SetLatency(simMs);
        sim.SetEnabled(enabled);

        Debug.Log($"[LatencyTest] Simulated latency {(enabled ? $"ENABLED ({targetRttMs} ms target RTT)" : "DISABLED")}");
    }

    public long GetCurrentRttMs()
    {
        NetworkManager nm = InstanceFinder.NetworkManager;
        if (nm == null || nm.TimeManager == null) return 0;
        return nm.TimeManager.RoundTripTime;
    }
}
