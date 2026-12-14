# JamInEye — Shadow & Light Multiplayer Race (DGD0005 Final Project)

**Unity Version:** `6000.0.59f2`  
**FishNet Version:** `4.7.3R` (with `Multipass`: `Tugboat` UDP + `Bayou` WebSocket TCP)  
**Platforms:** Windows PC (Mouse + Keyboard) & Android (Touch + Virtual Joystick)  
**Branches:**
- **`Dedicated`** — Part A: Dedicated Server architecture (separate headless Linux/Windows server process; nobody plays on the server; clients connect by IP & Port `7770`).
- **`Listen`** — Part B: Listen Server architecture (one player presses **Start Host** and plays as Player 1; the guest joins using the Host's LAN IP & Port `7770`).

---

## Game Overview — Asymmetric Shadow Orb vs. Light Orb Race

Two players race from the start of the level (`Level_2`) to the golden **Finish Line** at the end, using **exact opposite survival rules**:

| Rule | Shadow Orb (Player 1 — Dark/Purple) | Light Orb (Player 2 — White/Gold) |
| :--- | :--- | :--- |
| **Safe Zone (Heals + Swims + Overcharges)** | Inside **Shadow Zones** | In **Sunlight** (outside Shadow Zones) |
| **Danger Zone (HP Drains)** | In **Sunlight** | Inside **Shadow Zones** |
| **Overcharge Death** | Staying in Shadows too long at full HP → respawn at Start | Staying in Sunlight too long at full HP → respawn at Start |
| **Obstacles & Patrols** | **Bright** obstacles/patrols send you to Start; **Dark** bounce safely | **Dark** obstacles/patrols send you to Start; **Bright** bounce safely |
| **Touching Each Other** | **Mutual Annihilation** — both orbs explode and respawn at Start! | **Mutual Annihilation** — both orbs explode and respawn at Start! |
| **Match Start & Objective** | Match waits frozen until **both** players join. First orb to reach the golden **Finish Line** wins! | Match waits frozen until **both** players join. First orb to reach the golden **Finish Line** wins! |

Late-joining players (3rd+ client) enter as **Spectators** and immediately receive the full synchronized match state (`ShadowProgress`, `LightProgress`, `ShadowScore`, `LightScore`, `MatchTimer`, `Feed`, and all moving patrol hazards).

---

## Controls (Cross-Platform)

| Platform | Swim (in Safe Zone) | Slingshot Launch | Toggle 150 ms Latency | Cheat Tests |
| :--- | :--- | :--- | :--- | :--- |
| **PC (Windows)** | `W A S D` / Arrow Keys | Click & drag anywhere, release to launch | `L` key or HUD button | `C` / `X` / `T` / `G` or HUD drawer |
| **Mobile (Android)** | Bottom-left **Virtual Joystick** | Touch & drag on right play area, release to launch | Tap **`150 ms Latency`** button | Tap **`Show Cheat Tests`** drawer |

---

## How to Start — Part A (`Dedicated` Branch)

### 1. Open the Project
1. Clone this repository and switch to branch **`Dedicated`**:
   ```bash
   git checkout Dedicated
   ```
2. Open the `JamInEye` folder in **Unity `6000.0.59f2`**.
3. Open `Assets/Ates/Scenes/MultiplayerArena.unity` (if needed, click **JamInEye Multiplayer ▸ 1. Setup Multiplayer Race Level (from Level_2)**).

### 2. Run the Dedicated Server (Separate Program — Nobody Plays on the Server)
- **Option A — Cloud Linux Dedicated Server (AWS EC2 Ubuntu x86_64):**
  1. Click **JamInEye Multiplayer ▸ 6. Build Linux Dedicated Server (Cloud VPS)**.
  2. Upload `Builds/LinuxServer/` to your Linux server and open **UDP `7770`** and **TCP `7770`** in the firewall/security group.
  3. Run:
     ```bash
     chmod +x JamInEyeServer.x86_64
     ./JamInEyeServer.x86_64 -server -batchmode -nographics -port 7770
     ```
- **Option B — Local Windows Dedicated Server:**
  1. Click **JamInEye Multiplayer ▸ 2. Build Windows Dedicated Server (Headless)**.
  2. Run `Builds/DedicatedServer/JamInEyeServer.exe` (or run any standalone build with `-server -batchmode -nographics -port 7770`).

### 3. Connect Two Clients (PC / Android)
1. Build or launch clients via **JamInEye Multiplayer ▸ 3. Build Windows Client** and/or **5. Build Android APK**.
2. On **both devices**, enter the Dedicated Server's **IP address** and port **`7770`**, and click **Join Server (Start Client)**.
   - Player 1 spawns as the **Shadow Orb** and waits cleanly (`WAITING FOR SECOND PLAYER...`).
   - Player 2 spawns as the **Light Orb** and the race begins immediately for both players!

### 4. Authority & Anti-Cheat Demo (Dedicated Server)
Open **Show Cheat Tests** (or press `C`, `X`, `T`, `G`):
- **`[C]` Input Spam (20×):** Server's 30 ms rate limit rejects 19 inputs, increments `Rejected Inputs`, and logs `[Server] Rejected input ...: too fast.`.
- **`[X]` 500× Speed Launch:** Server clamps `dragDelta` to `maxDragDistance`.
- **`[T]` TP Finish:** Client teleports locally onto the Finish Line without an RPC; server snaps the orb back within 1 tick and refuses any fake win.
- **`[G]` Score=99 / HP=999:** Local `SyncVar` writes are ignored by the server.

---

## How to Start — Part B (`Listen` Branch)

In this version there is **no separate server program**. Player 1's computer runs both the server and Player 1's game; Player 2 (the Guest) joins using Player 1's LAN IP.

### 1. Open & Build
1. Switch to branch **`Listen`**:
   ```bash
   git checkout Listen
   ```
2. Open `JamInEye` in **Unity `6000.0.59f2`** and open `Assets/Ates/Scenes/MultiplayerArena.unity`.
3. Build for your two computers/devices:
   - **PC:** **JamInEye Multiplayer ▸ 3. Build Windows Client (Development - 150ms Latency Ready)**
   - **Android:** **JamInEye Multiplayer ▸ 5. Build Android APK (Development)**

### 2. Start Host & Join as Guest
- **Option A — Over the Internet (Unity Relay Join Code — +5 Bonus Points, works across different Wi-Fi/houses):**
  1. On **Computer 1 (Host)**: Click **`Host via Relay (Get Join Code)`**. The HUD displays a 6-character **`JOIN CODE: XXXXXX`** (and copies it to your clipboard). Player 1 spawns as the **Shadow Orb** (`RTT: 0 ms (HOST)`) and waits (`WAITING FOR SECOND PLAYER...`).
  2. On **Computer 2 (Guest)** (on any Wi-Fi or mobile network): Type that 6-character code into **`Code:`** and click **`Join Relay`**. Player 2 spawns as the **Light Orb**, and the race begins immediately!
- **Option B — Same Wi-Fi (Direct LAN IP):**
  1. On **Computer 1 (Host)**: Click **`Start LAN Host (Same Wi-Fi)`**. Note the **`Host LAN IP: <192.168.x.x>:7770`**.
  2. On **Computer 2 (Guest)**: Enter that IP and port `7770`, then click **`Join LAN IP (Same Wi-Fi)`**.

### 3. Demonstrating Host Authority vs. Guest Cheats (Part B Rubric)
1. **Guest tries to cheat** (press **`[C]`**, **`[X]`**, **`[T]`**, or **`[G]`** on Computer 2):
   - `[C]` Spam: Rejected by the Host's 30 ms rate limit (`Rejected Inputs` +19).
   - `[X]` 500× Launch: Clamped to normal speed by the Host.
   - `[T]` TP Finish: Guest snaps back within 1 tick and does **not** win.
   - `[G]` Score=99 & HP=999: Refused — neither screen changes.
2. **Host uses the exact same buttons** (press **`[G]`** or **`[T]`** on Computer 1):
   - **`[G]` Score=99 & HP=999:** Succeeds immediately and replicates **`99`** onto **both** the Host's and Guest's scoreboards because the Host **is** the server!
   - **`[T]` TP Finish:** Teleports the Host directly onto the Finish Line on **both** screens and triggers an immediate Host win!

### 4. Testing 150 ms Latency (Host Advantage)
- Click **`150 ms Latency: OFF [L]`** (or press **`L`**) on the Guest.
- The Guest's HUD shows **`RTT: ~150 ms`** and feels the delay, while the Host stays at **`RTT: 0 ms (HOST)`** — demonstrating Listen Server host advantage.

### 5. Weak Point of Listen Server (`HOST LEFT`)
- On Computer 1 (Host), click **`Stop Host (Ends Match for Guest)`** or close the game window.
- Computer 2 (Guest) immediately disconnects and displays the **`HOST LEFT — MATCH ENDED!`** screen — proving that when the Host leaves in a Listen Server, the entire match dies for everyone.
