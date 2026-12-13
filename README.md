# JamInEye — Shadow & Light Multiplayer (DGD0005 Final Project)

**Unity Version:** `6000.0.59f2`  
**FishNet Version:** `4.7.3R`  
**Platforms:** Windows / macOS (Mouse + Keyboard) & Cross-Platform Mobile (Android & iOS Touch + Virtual Joystick)  
**Branches:**
- **`Dedicated`** — Part A: Dedicated Server architecture (separate headless/non-playing server process; clients connect by IP & Port).
- **`Listen`** — Part B: Listen Server architecture (one player hosts and plays; guest joins via Host IP or Unity Relay join code).

---

## Game Overview — Asymmetric Shadow Orb vs. Light Orb

Two players compete in a top-down 2D soft-body physics arena with **exact opposite survival rules**:

| Rule | Shadow Orb (Player 1 — Dark) | Light Orb (Player 2 — White) |
| :--- | :--- | :--- |
| **Safe Zone (Heals + Swims + Overcharges)** | Inside **Shadow Zones** | In **Sunlight** (outside Shadow Zones) |
| **Danger Zone (HP Drains)** | In **Sunlight** | Inside **Shadow Zones** |
| **Overcharge Death** | Staying in Shadows too long at full HP (`Consumed by Darkness`) | Staying in Sunlight too long at full HP (`Overexposed by Sunlight`) |
| **Patrolling Hazards** | **Bright** creatures kill; **Dark** creatures bounce safely | **Dark** creatures kill; **Bright** creatures bounce safely |
| **Touching Each Other** | **Mutual Annihilation** — both orbs destroy each other on contact! | **Mutual Annihilation** — both orbs destroy each other on contact! |
| **Objective** | Capture the server-controlled **Eclipse Orb** (+1) or outlast opponent (+1); first to **5 points** wins. | Capture the server-controlled **Eclipse Orb** (+1) or outlast opponent (+1); first to **5 points** wins. |

Late-joining players (3rd+ client) enter as **Spectators** and immediately receive the full synchronized match state (`ShadowScore`, `LightScore`, `MatchTimer`, `Feed`, Eclipse Orb position, and patrol positions).

---

## Controls (Cross-Platform)

| Platform | Swim (in Safe Zone) | Slingshot Launch | Toggle 150 ms Latency | Cheat Tests |
| :--- | :--- | :--- | :--- | :--- |
| **PC (Windows / macOS)** | `W A S D` / Arrow Keys | Click & drag anywhere, release to launch | `L` key or HUD button | `C` / `X` / `T` / `G` or HUD drawer |
| **Mobile (Android & iOS)** | Bottom-left **Virtual Joystick** | Touch & drag on right play area, release to launch | Tap **`150 ms Latency`** button | Tap **`Show Cheat Tests`** drawer |

---

## How to Start — Part A (`Dedicated` Branch)

### 1. Open the Project
1. Clone this repository and switch to branch **`Dedicated`**.
2. Open the folder `JamInEye` in **Unity `6000.0.59f2`**.
3. Open `Assets/Ates/Scenes/MultiplayerArena.unity` (if not created yet, click **JamInEye Multiplayer ▸ 1. Setup Dedicated Arena Scene & Prefabs** in the top menu bar).

### 2. Run the Dedicated Server (Separate Process — Nobody Plays on the Server)
- **Option A — Dedicated Server Build (recommended for grading):**
  1. Click **JamInEye Multiplayer ▸ 2. Build Windows Dedicated Server (Headless)** (or build Standalone with **Server Build** checked).
  2. Run `Builds/DedicatedServer/JamInEyeServer.exe` (or run any standalone build with `-server -batchmode -nographics -port 7770`).
  3. Note the server's LAN IPv4 address printed in the console/HUD (for example `192.168.1.42`, port `7770`).
- **Option B — Server in Editor:**
  1. Press **Play** in `MultiplayerArena.unity`.
  2. Click **Start Dedicated Server (No Player)**. The HUD displays your LAN IP and connected clients.

### 3. Connect Two Clients (PC, Android, or iOS on the Same Network)
1. Start the game on **Computer 1** (or Android/iOS phone) and **Computer 2**.
2. Enter the Dedicated Server's **IP address** and port **`7770`**.
3. Click **Join Server (Start Client)** on both devices:
   - First client becomes the **Shadow Orb** (left shadow sanctuary).
   - Second client becomes the **Light Orb** (right sunlit sanctuary).
   - A third client joining late becomes a **Spectator** and immediately sees the live score, timer, and arena state.

### 4. Testing Authority & Cheats (All Refused by Dedicated Server)
Open **Show Cheat Tests** (or press `C`, `X`, `T`, `G` on PC):
- **`[C]` Input Spam (20×):** Server's 30 ms rate limit rejects 19 inputs, logs `[Server] Rejected input from client ...: too fast.`, and increments `Rejected Inputs`.
- **`[X]` Speed Hack (500× Launch):** Server clamps `dragDelta` to `maxDragDistance`; the orb moves at normal speed.
- **`[T]` Local Teleport:** Client overwrites `transform.position` locally; server-authoritative `NetworkTransform` snaps the orb back within a tick.
- **`[G]` Score=99 / HP=999:** Client writes directly to `SyncVar`s; server ignores local writes and both screens stay unchanged.

### 5. Testing 150 ms Latency
- Make sure clients are run in **Unity Editor** or a **Development Build** (**JamInEye Multiplayer ▸ 3. Build Windows Client (Development)** / **5. Build Android APK (Development)**).
- Click **`150 ms Latency: OFF [L]`** (or press **`L`**) to simulate 150 ms RTT via FishNet's `LatencySimulator`.
- Observe `RTT: ~150 ms` on the HUD. Both clients feel equal delay in Dedicated Server mode, smoothed by `NetworkTransform` interpolation and instant local aim/soft-body stretch feedback.

### 6. Exporting for Android & iOS
1. In **Unity Hub ▸ Installs ▸ 6000.0.59f2 ▸ Add Modules**, install **Android Build Support** (and **iOS Build Support** for Apple devices).
2. Click **JamInEye Multiplayer ▸ 4. Configure Mobile Settings (Android & iOS)**.
3. **Android:** Click **JamInEye Multiplayer ▸ 5. Build Android APK (Development)** and install `Builds/Android/JamInEyeClient.apk` on your phone.
4. **iOS (Apple):** Switch Build Profile to **iOS**, export the Xcode project, and build/deploy to your iPhone/iPad via Xcode on macOS.
