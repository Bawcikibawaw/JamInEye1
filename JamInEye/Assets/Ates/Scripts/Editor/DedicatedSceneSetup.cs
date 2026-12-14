#if UNITY_EDITOR
using System.IO;
using System.Reflection;
using FishNet.Component.Spawning;
using FishNet.Component.Transforming;
using FishNet.Managing;
using FishNet.Managing.Client;
using FishNet.Managing.Observing;
using FishNet.Managing.Server;
using FishNet.Managing.Statistic;
using FishNet.Managing.Timing;
using FishNet.Managing.Transporting;
using FishNet.Object;
using FishNet.Transporting.Bayou;
using FishNet.Transporting.Multipass;
using FishNet.Transporting.Tugboat;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

/// <summary>
/// Builds the Dedicated Server Multiplayer Arena scene and prefabs for JamInEye (Shadow Orb vs Light Orb),
/// plus provides one-click cross-platform build helpers (Windows Dedicated Server, Windows Client, Android APK, iOS prep).
/// Never modifies existing single-player scenes (Level_0, Level_1, Level_2, MainMenu).
/// </summary>
[InitializeOnLoad]
public static class DedicatedSceneSetup
{
    private const string SourceLevel2Path = "Assets/Ates/Scenes/Levels/Level_2.unity";
    private const string SourceLevel1Path = "Assets/Ates/Scenes/Levels/Level_1.unity";
    private const string ArenaScenePath = "Assets/Ates/Scenes/MultiplayerArena.unity";
    private const string PlayerPrefabPath = "Assets/Ates/Prefabs/Multiplayer/NetworkSlimePlayer.prefab";
    private const ulong PlayerAssetPathHash = 9182736451029384756UL;

    static DedicatedSceneSetup()
    {
        EditorApplication.delayCall += TryAutoBuildIfMissing;
    }

    private static void TryAutoBuildIfMissing()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating)
            return;

        if (!File.Exists(ArenaScenePath) || !File.Exists(PlayerPrefabPath))
        {
            SetupDedicatedArena();
        }
    }

    [MenuItem("JamInEye Multiplayer/1. Setup Multiplayer Race Level (from Level_2)")]
    public static void SetupDedicatedArena()
    {
        BuildMultiplayerFromLevel(SourceLevel2Path);
    }

    [MenuItem("JamInEye Multiplayer/1b. Setup Multiplayer Race Level (from Level_1)")]
    public static void SetupDedicatedArenaFromLevel1()
    {
        BuildMultiplayerFromLevel(SourceLevel1Path);
    }

    private static void BuildMultiplayerFromLevel(string sourceLevelPath)
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            Debug.LogWarning("[DedicatedSceneSetup] Exit Play Mode before running setup.");
            return;
        }

        EnsureDirectory("Assets/Ates/Prefabs/Multiplayer");
        EnsureDirectory("Assets/Ates/Sprites/Multiplayer");
        EnsureDirectory("Assets/Ates/Scenes");

        // 0. Ensure persistent Sprite assets exist on disk so saved prefabs & scenes never lose sprites
        Sprite circleSprite = EnsureSpriteAsset("Assets/Ates/Sprites/Multiplayer/MP_Circle.png", RuntimeSpriteFactory.GetCircleSprite().texture);
        Sprite ringSprite = EnsureSpriteAsset("Assets/Ates/Sprites/Multiplayer/MP_Ring.png", RuntimeSpriteFactory.GetRingSprite().texture);
        Sprite squareSprite = EnsureSpriteAsset("Assets/Ates/Sprites/Multiplayer/MP_Square.png", RuntimeSpriteFactory.GetSquareSprite().texture);

        // 1. Create or update the server-authoritative NetworkSlimePlayer prefab
        NetworkObject playerPrefab = CreateOrUpdatePlayerPrefab(circleSprite, ringSprite);
        FishNet.Editing.RefreshDefaultPrefabsMenu.RebuildDefaultPrefabs();

        // 2. Clone the real JamInEye level into MultiplayerArena.unity (never touches original level!)
        Scene scene;
        if (File.Exists(sourceLevelPath))
        {
            AssetDatabase.DeleteAsset(ArenaScenePath);
            AssetDatabase.CopyAsset(sourceLevelPath, ArenaScenePath);
            AssetDatabase.Refresh();
            scene = EditorSceneManager.OpenScene(ArenaScenePath, OpenSceneMode.Single);
            ConvertRealLevelToMultiplayerRace(playerPrefab, circleSprite, ringSprite, squareSprite);
        }
        else
        {
            Debug.LogWarning($"[DedicatedSceneSetup] Source level {sourceLevelPath} not found, falling back to arena.");
            scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            PopulateArenaScene(playerPrefab, circleSprite, ringSprite, squareSprite);
        }

        EditorSceneManager.SaveScene(scene, ArenaScenePath);

        // Assign persistent valid FishNet SceneIds on all scene NetworkObjects and re-save
        EnsureSceneNetworkObjectIds();
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene, ArenaScenePath);

        AddSceneToBuildSettings(ArenaScenePath, makeFirst: true);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        Debug.Log($"[DedicatedSceneSetup] Multiplayer Race Level ready from {sourceLevelPath} -> {ArenaScenePath}!");
    }

    [MenuItem("JamInEye Multiplayer/2. Build Windows Dedicated Server (Headless)")]
    public static void BuildWindowsDedicatedServer()
    {
        EnsureSceneReady();
        BuildPlayerOptions opts = new BuildPlayerOptions
        {
            scenes = new[] { ArenaScenePath },
            locationPathName = "Builds/DedicatedServer/JamInEyeServer.exe",
            target = BuildTarget.StandaloneWindows64,
            subtarget = (int)StandaloneBuildSubtarget.Server,
            options = BuildOptions.Development
        };
        var report = BuildPipeline.BuildPlayer(opts);
        Debug.Log($"[DedicatedSceneSetup] Dedicated Server build result: {report.summary.result} -> {opts.locationPathName}");
    }

    [MenuItem("JamInEye Multiplayer/3. Build Windows Client (Development - 150ms Latency Ready)")]
    public static void BuildWindowsClient()
    {
        EnsureSceneReady();
        BuildPlayerOptions opts = new BuildPlayerOptions
        {
            scenes = new[] { ArenaScenePath },
            locationPathName = "Builds/WindowsClient/JamInEyeClient.exe",
            target = BuildTarget.StandaloneWindows64,
            subtarget = (int)StandaloneBuildSubtarget.Player,
            options = BuildOptions.Development
        };
        var report = BuildPipeline.BuildPlayer(opts);
        Debug.Log($"[DedicatedSceneSetup] Windows Client build result: {report.summary.result} -> {opts.locationPathName}");
    }

    [MenuItem("JamInEye Multiplayer/4. Configure Mobile Settings (Android & iOS)")]
    public static void ConfigureMobileSettings()
    {
        PlayerSettings.defaultInterfaceOrientation = UIOrientation.AutoRotation;
        PlayerSettings.allowedAutorotateToLandscapeLeft = true;
        PlayerSettings.allowedAutorotateToLandscapeRight = true;
        PlayerSettings.allowedAutorotateToPortrait = false;
        PlayerSettings.allowedAutorotateToPortraitUpsideDown = false;
        PlayerSettings.runInBackground = true;
        PlayerSettings.Android.forceInternetPermission = true;
        PlayerSettings.iOS.requiresFullScreen = true;

        // BlueStacks + universal Android stability: use OpenGLES3 (Vulkan crashes BlueStacks)
        // and include both ARM64 (real Android phones) and X86_64 (BlueStacks / PC emulators).
        PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, false);
        PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, new[] { GraphicsDeviceType.OpenGLES3 });
        PlayerSettings.SetScriptingBackend(NamedBuildTarget.Android, ScriptingImplementation.IL2CPP);
        PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64 | AndroidArchitecture.X86_64;

        Debug.Log("[DedicatedSceneSetup] Configured Android (OpenGLES3 + ARM64 & x86_64 for phones & BlueStacks) & iOS settings.");
    }

    [MenuItem("JamInEye Multiplayer/5. Build Android APK (Development)")]
    public static void BuildAndroidApk()
    {
        EnsureSceneReady();
        ConfigureMobileSettings();
        BuildPlayerOptions opts = new BuildPlayerOptions
        {
            scenes = new[] { ArenaScenePath },
            locationPathName = "Builds/Android/JamInEyeClient.apk",
            target = BuildTarget.Android,
            options = BuildOptions.Development
        };
        var report = BuildPipeline.BuildPlayer(opts);
        Debug.Log($"[DedicatedSceneSetup] Android APK build result: {report.summary.result} -> {opts.locationPathName}");
    }

    [MenuItem("JamInEye Multiplayer/6. Build Linux Dedicated Server (Cloud VPS)")]
    public static void BuildLinuxDedicatedServer()
    {
        EnsureSceneReady();
        BuildPlayerOptions opts = new BuildPlayerOptions
        {
            scenes = new[] { ArenaScenePath },
            locationPathName = "Builds/LinuxServer/JamInEyeServer.x86_64",
            target = BuildTarget.StandaloneLinux64,
            subtarget = (int)StandaloneBuildSubtarget.Server,
            options = BuildOptions.Development
        };
        var report = BuildPipeline.BuildPlayer(opts);
        Debug.Log($"[DedicatedSceneSetup] Linux Dedicated Server build result: {report.summary.result} -> {opts.locationPathName}");
    }

    [MenuItem("JamInEye Multiplayer/7. Export iOS Xcode Project (Native iPhone App)")]
    public static void ExportIOSXcodeProject()
    {
        EnsureSceneReady();
        ConfigureMobileSettings();
        BuildPlayerOptions opts = new BuildPlayerOptions
        {
            scenes = new[] { ArenaScenePath },
            locationPathName = "Builds/iOS_Xcode",
            target = BuildTarget.iOS,
            options = BuildOptions.Development
        };
        var report = BuildPipeline.BuildPlayer(opts);
        Debug.Log($"[DedicatedSceneSetup] iOS Xcode export result: {report.summary.result} -> {opts.locationPathName}");
    }

    [MenuItem("JamInEye Multiplayer/8. Build WebGL (iPhone Safari over Internet)")]
    public static void BuildWebGLForIPhone()
    {
        EnsureSceneReady();
        PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Disabled;
        PlayerSettings.WebGL.decompressionFallback = true;
        PlayerSettings.runInBackground = true;

        BuildPlayerOptions opts = new BuildPlayerOptions
        {
            scenes = new[] { ArenaScenePath },
            locationPathName = "Builds/WebGL",
            target = BuildTarget.WebGL,
            options = BuildOptions.Development
        };
        var report = BuildPipeline.BuildPlayer(opts);
        Debug.Log($"[DedicatedSceneSetup] WebGL (iPhone Safari) build result: {report.summary.result} -> {opts.locationPathName}");
    }

    private static void EnsureSceneReady()
    {
        if (!File.Exists(ArenaScenePath) || !File.Exists(PlayerPrefabPath))
            SetupDedicatedArena();
    }

    private static Sprite EnsureSpriteAsset(string assetPath, Texture2D sourceTex)
    {
        if (!File.Exists(assetPath))
        {
            byte[] png = sourceTex.EncodeToPNG();
            File.WriteAllBytes(assetPath, png);
            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceSynchronousImport);
        }

        TextureImporter importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
        if (importer != null && importer.textureType != TextureImporterType.Sprite)
        {
            importer.textureType = TextureImporterType.Sprite;
            importer.alphaIsTransparency = true;
            importer.spritePixelsPerUnit = assetPath.EndsWith("MP_Square.png") ? 4f : 100f;
            importer.filterMode = assetPath.EndsWith("MP_Square.png") ? FilterMode.Point : FilterMode.Bilinear;
            importer.SaveAndReimport();
        }

        return AssetDatabase.LoadAssetAtPath<Sprite>(assetPath);
    }

    private static NetworkObject CreateOrUpdatePlayerPrefab(Sprite circleSprite, Sprite ringSprite)
    {
        // Use the white circle sprite so SpriteRenderer.color cleanly tints Shadow Orb (dark) vs Light Orb (pure white)!
        // (Head.png is baked black, so multiplying it by white would still render black.)
        Sprite bodySprite = circleSprite;
        Sprite eyeSprite = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/Ates/Sprites/eyes.png");
        if (eyeSprite == null) eyeSprite = circleSprite;

        GameObject root = new GameObject("NetworkSlimePlayer");
        root.tag = "Player";

        Rigidbody2D rb = root.AddComponent<Rigidbody2D>();
        rb.gravityScale = 0f;
        rb.freezeRotation = true;
        rb.collisionDetectionMode = CollisionDetectionMode2D.Continuous;
        rb.interpolation = RigidbodyInterpolation2D.Interpolate;

        CircleCollider2D col = root.AddComponent<CircleCollider2D>();
        col.radius = 0.52f;

        NetworkObject nob = root.AddComponent<NetworkObject>();
        SetPrefabAssetPathHash(nob, PlayerAssetPathHash);

        NetworkTransform nt = root.AddComponent<NetworkTransform>();
        ConfigureNetworkTransform(nt, clientAuthoritative: false, interpolation: 2);

        NetworkSlimePlayer player = root.AddComponent<NetworkSlimePlayer>();

        // Visual aura ring (high sorting order so orbs always render above level tilemaps & furniture)
        GameObject auraGo = new GameObject("Aura");
        auraGo.transform.SetParent(root.transform, false);
        auraGo.transform.localScale = new Vector3(1.55f, 1.55f, 1f);
        SpriteRenderer auraSr = auraGo.AddComponent<SpriteRenderer>();
        auraSr.sprite = ringSprite;
        auraSr.sortingOrder = 14;

        // Visual slime body
        GameObject bodyGo = new GameObject("Body");
        bodyGo.transform.SetParent(root.transform, false);
        bodyGo.transform.localScale = Vector3.one;
        SpriteRenderer bodySr = bodyGo.AddComponent<SpriteRenderer>();
        bodySr.sprite = bodySprite;
        bodySr.sortingOrder = 15;

        // Visual eye
        GameObject eyeGo = new GameObject("Eye");
        eyeGo.transform.SetParent(root.transform, false);
        eyeGo.transform.localScale = new Vector3(0.45f, 0.45f, 1f);
        SpriteRenderer eyeSr = eyeGo.AddComponent<SpriteRenderer>();
        eyeSr.sprite = eyeSprite;
        eyeSr.sortingOrder = 16;

        // 8 soft-body perimeter visual nodes
        Transform[] edgeNodes = new Transform[8];
        for (int i = 0; i < 8; i++)
        {
            float ang = i * Mathf.PI * 2f / 8f;
            GameObject node = new GameObject($"SoftBone_{i}");
            node.transform.SetParent(root.transform, false);
            node.transform.localPosition = new Vector3(Mathf.Cos(ang) * 0.42f, Mathf.Sin(ang) * 0.42f, 0f);
            edgeNodes[i] = node.transform;
        }

        // Trajectory line
        GameObject lineGo = new GameObject("TrajectoryLine");
        lineGo.transform.SetParent(root.transform, false);
        LineRenderer lr = lineGo.AddComponent<LineRenderer>();
        lr.enabled = false;
        lr.useWorldSpace = true;
        lr.startWidth = 0.10f;
        lr.endWidth = 0.03f;
        lr.sortingOrder = 25;
        Material lineMat = new Material(Shader.Find("Sprites/Default"));
        lr.sharedMaterial = lineMat;
        lr.startColor = new Color(1f, 0.9f, 0.3f, 0.95f);
        lr.endColor = new Color(1f, 0.9f, 0.3f, 0.1f);

        player.bodyRenderer = bodySr;
        player.eyeRenderer = eyeSr;
        player.auraRenderer = auraSr;
        player.trajectoryLine = lr;
        player.visualEdgeBones = edgeNodes;

        GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, PlayerPrefabPath);
        Object.DestroyImmediate(root);

        NetworkObject savedNob = saved.GetComponent<NetworkObject>();
        SetPrefabAssetPathHash(savedNob, PlayerAssetPathHash);
        EditorUtility.SetDirty(saved);
        return savedNob;
    }

    private static void ConvertRealLevelToMultiplayerRace(NetworkObject playerPrefab, Sprite circleSprite, Sprite ringSprite, Sprite squareSprite)
    {
        // 1. Read Start position from the single-player Blob-Player
        Vector2 shadowSpawn = new Vector2(18f, -40f);
        SlimeThrower spPlayer = Object.FindFirstObjectByType<SlimeThrower>();
        if (spPlayer != null)
        {
            shadowSpawn = spPlayer.transform.position;
        }
        else
        {
            GameObject blob = GameObject.Find("Blob-Player");
            if (blob != null) shadowSpawn = blob.transform.position;
        }

        // 2. Read Finish Line position & bounds from LevelTrigger
        Vector2 finishPos = shadowSpawn + new Vector2(45f, 0f);
        Vector2 finishSize = new Vector2(3.2f, 16f);
        LevelTrigger spTrigger = Object.FindFirstObjectByType<LevelTrigger>();
        if (spTrigger != null)
        {
            BoxCollider2D trigCol = spTrigger.GetComponent<BoxCollider2D>();
            if (trigCol != null)
            {
                finishPos = trigCol.bounds.center;
                finishSize = new Vector2(Mathf.Max(2.2f, trigCol.bounds.size.x), Mathf.Max(4f, trigCol.bounds.size.y));
            }
            else
            {
                finishPos = spTrigger.transform.position;
            }
        }

        // 3. Collect all real WaypointPath patrol routes before removing single-player spawner
        var patrolRoutes = new System.Collections.Generic.List<Vector2[]>();
        foreach (WaypointPath wp in Object.FindObjectsByType<WaypointPath>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            Transform[] pts = wp.GetWaypoints();
            if (pts != null && pts.Length >= 2)
            {
                Vector2[] arr = new Vector2[pts.Length];
                for (int i = 0; i < pts.Length; i++)
                    arr[i] = pts[i].position;
                patrolRoutes.Add(arr);
            }
        }

        // 4. Remove single-player-only objects (keep Ground, Walls, Furniture, Obstacles, Tile Shadows, Lights, Audio!)
        string[] removeByName = { "Blob-Player", "PauseCanvas", "ChargeCanvas", "GameTimer", "SceneFadeIn", "LevelManager", "WaypointRegistry", "CinemachineCamera", "Global Volume" };
        foreach (string objName in removeByName)
        {
            GameObject go = GameObject.Find(objName);
            if (go != null) Object.DestroyImmediate(go);
        }
        foreach (SlimeThrower st in Object.FindObjectsByType<SlimeThrower>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            Object.DestroyImmediate(st.gameObject);
        foreach (LevelTrigger lt in Object.FindObjectsByType<LevelTrigger>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            Object.DestroyImmediate(lt.gameObject);
        foreach (WaypointPathRegistry reg in Object.FindObjectsByType<WaypointPathRegistry>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            Object.DestroyImmediate(reg.gameObject);
        foreach (ShadowZone sz in Object.FindObjectsByType<ShadowZone>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            // Keep the Collider2D on the Shadows layer so NetworkShadowArea.IsPointInShadow detects all real level shadows!
            Object.DestroyImmediate(sz);
        }
        // Strip single-player ObstacleCollision & editor-only TilemapGroupedShadowBuilder so they don't run on mobile/server
        foreach (MonoBehaviour mb in Object.FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (mb == null) continue;
            string tn = mb.GetType().Name;
            if (tn == "ObstacleCollision" || tn == "TilemapGroupedShadowBuilder")
                Object.DestroyImmediate(mb);
        }

        // 5. Compute safe Sunlit spawn for Light Orb right near Shadow Orb start (outside Shadows & Walls/Obstacles)
        Physics2D.SyncTransforms();
        Vector2 lightSpawn = FindSunlitSpawnNear(shadowSpawn, finishPos);
        Debug.Log($"[DedicatedSceneSetup] Real level spawns -> Shadow: {shadowSpawn}, Light: {lightSpawn}, Finish: {finishPos} (size {finishSize})");

        // 6. Configure Main Camera cleanly at root with MultiplayerCameraFollow (no Cinemachine, no mobile-crashing PostProcessing)
        Camera mainCam = Camera.main;
        if (mainCam == null)
        {
            GameObject camGo = new GameObject("Main Camera");
            camGo.tag = "MainCamera";
            mainCam = camGo.AddComponent<Camera>();
            camGo.AddComponent<AudioListener>();
        }
        mainCam.transform.SetParent(null, true);
        mainCam.transform.localScale = Vector3.one;
        GameObject oldCamParent = GameObject.Find("Camera");
        if (oldCamParent != null && oldCamParent != mainCam.gameObject)
            Object.DestroyImmediate(oldCamParent);

        foreach (Component comp in mainCam.GetComponents<Component>())
        {
            if (comp == null) continue;
            string tn = comp.GetType().Name;
            if (tn.Contains("Cinemachine"))
            {
                Object.DestroyImmediate(comp);
            }
            else if (tn == "UniversalAdditionalCameraData")
            {
                SerializedObject uacSo = new SerializedObject(comp);
                SetBoolProp(uacSo, "m_RenderPostProcessing", false);
                SetBoolProp(uacSo, "m_AllowHDROutput", false);
                SetIntProp(uacSo, "m_Antialiasing", 0);
                uacSo.ApplyModifiedPropertiesWithoutUndo();
            }
        }
        mainCam.orthographic = true;
        mainCam.orthographicSize = 7.5f;
        mainCam.allowHDR = false;
        mainCam.allowMSAA = false;
        mainCam.clearFlags = CameraClearFlags.SolidColor;
        mainCam.backgroundColor = new Color(0.10f, 0.10f, 0.14f, 1f);
        mainCam.transform.position = new Vector3(shadowSpawn.x, shadowSpawn.y, -10f);
        MultiplayerCameraFollow camFollow = GetOrAdd<MultiplayerCameraFollow>(mainCam.gameObject);
        camFollow.defaultFallbackPos = shadowSpawn;

        // 7. Create FishNet NetworkManager (Multipass = Tugboat IPv4 UDP 7770 + Bayou WS TCP 7770)
        CreateConfiguredNetworkManager(playerPrefab);

        // 8. Create GameState Scene NetworkObject (Race to the End: 1 finish wins)
        GameObject gsGo = new GameObject("GameState");
        gsGo.AddComponent<NetworkObject>();
        NetworkGameState gs = gsGo.AddComponent<NetworkGameState>();
        gs.defaultWinningScore = 1;

        // 9. Create Server-Authoritative Finish Line at the exact LevelTrigger exit
        GameObject finishGo = new GameObject("FinishLine");
        finishGo.transform.position = new Vector3(finishPos.x, finishPos.y, 0f);
        finishGo.AddComponent<NetworkObject>();
        BoxCollider2D finishCol = finishGo.AddComponent<BoxCollider2D>();
        finishCol.isTrigger = true;
        finishCol.size = finishSize;
        NetworkFinishLine finishLine = finishGo.AddComponent<NetworkFinishLine>();
        finishLine.shadowSpawnPosition = shadowSpawn;
        finishLine.lightSpawnPosition = lightSpawn;
        finishLine.finishZoneSize = finishSize;

        GameObject finishGlow = new GameObject("FinishGlow");
        finishGlow.transform.SetParent(finishGo.transform, false);
        finishGlow.transform.localScale = new Vector3(finishSize.x, finishSize.y, 1f);
        SpriteRenderer finishSr = finishGlow.AddComponent<SpriteRenderer>();
        finishSr.sprite = squareSprite;
        finishSr.color = new Color(1f, 0.85f, 0.15f, 0.35f);
        finishSr.sortingOrder = 10;
        finishLine.glowRenderer = finishSr;

        // Visual Start Marker Rings so players clearly see Shadow & Light starting spots
        CreateVisualSprite("ShadowStartRing", null, shadowSpawn, new Vector2(1.4f, 1.4f), new Color(0.5f, 0.25f, 1f, 0.55f), 8, ringSprite);
        CreateVisualSprite("LightStartRing", null, lightSpawn, new Vector2(1.4f, 1.4f), new Color(1f, 0.88f, 0.25f, 0.65f), 8, ringSprite);

        // 10. Create Server-Authoritative Patrolling Hazards on the real level's WaypointPaths
        Sprite ratSprite = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/Ates/Sprites/enemy_rat.png");
        Sprite rabbitSprite = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/Ates/Sprites/Rabbit.png");
        if (ratSprite == null) ratSprite = circleSprite;
        if (rabbitSprite == null) rabbitSprite = circleSprite;

        for (int i = 0; i < patrolRoutes.Count; i++)
        {
            bool isBright = (i % 2 == 0);
            Sprite spr = (i % 3 == 0) ? rabbitSprite : ratSprite;
            CreatePatrolHazard($"LevelPatrol_{(isBright ? "Bright" : "Dark")}_{i}", isBright, spr, patrolRoutes[i], 3.0f);
        }

        // 11. Cross-Platform HUD & EventSystem
        GameObject hudGo = new GameObject("MultiplayerHud");
        MultiplayerHud hud = hudGo.AddComponent<MultiplayerHud>();
        hud.allowListenHostButton = false;

        if (Object.FindFirstObjectByType<EventSystem>() == null)
        {
            GameObject esGo = new GameObject("EventSystem");
            esGo.AddComponent<EventSystem>();
            esGo.AddComponent<StandaloneInputModule>();
        }
    }

    private static Vector2 FindSunlitSpawnNear(Vector2 shadowSpawn, Vector2 finishPos)
    {
        int shadowMask = LayerMask.GetMask("Shadows");
        int solidMask = LayerMask.GetMask("Default", "Walls", "BrightObs", "DarkObs");
        Vector2 forward = (finishPos - shadowSpawn).normalized;
        if (forward.sqrMagnitude < 0.01f) forward = Vector2.right;

        float[] radii = { 1.6f, 2.2f, 2.8f, 3.4f, 4.2f, 5.2f };
        int angleSteps = 16;
        float baseAngle = Mathf.Atan2(forward.y, forward.x);

        foreach (float r in radii)
        {
            for (int step = 0; step < angleSteps; step++)
            {
                float offsetAngle = (step % 2 == 0 ? 1 : -1) * ((step + 1) / 2) * (Mathf.PI * 2f / angleSteps);
                float ang = baseAngle + offsetAngle;
                Vector2 candidate = shadowSpawn + new Vector2(Mathf.Cos(ang) * r, Mathf.Sin(ang) * r);

                bool inShadow = shadowMask != 0 && Physics2D.OverlapPoint(candidate, shadowMask) != null;
                if (inShadow) continue;

                bool blocked = solidMask != 0 && Physics2D.OverlapCircle(candidate, 0.52f, solidMask) != null;
                if (!blocked)
                    return candidate;
            }
        }

        return shadowSpawn + forward * 2.2f;
    }

    private static void CreateConfiguredNetworkManager(NetworkObject playerPrefab)
    {
        GameObject nmGo = new GameObject("NetworkManager");
        nmGo.AddComponent<NetworkManager>();
        ServerManager serverMgr = GetOrAdd<ServerManager>(nmGo);
        ClientManager clientMgr = GetOrAdd<ClientManager>(nmGo);
        TransportManager transportMgr = GetOrAdd<TransportManager>(nmGo);
        TimeManager timeMgr = GetOrAdd<TimeManager>(nmGo);
        GetOrAdd<FishNet.Managing.Scened.SceneManager>(nmGo);
        GetOrAdd<ObserverManager>(nmGo);
        StatisticsManager statsMgr = GetOrAdd<StatisticsManager>(nmGo);
        Multipass multipass = GetOrAdd<Multipass>(nmGo);
        Tugboat tugboat = GetOrAdd<Tugboat>(nmGo);
        Bayou bayou = GetOrAdd<Bayou>(nmGo);
        PlayerSpawner playerSpawner = GetOrAdd<PlayerSpawner>(nmGo);
        GetOrAdd<DedicatedServerBootstrap>(nmGo);
        GetOrAdd<LatencyTestController>(nmGo);

        SerializedObject tugSo = new SerializedObject(tugboat);
        SetIntProp(tugSo, "_port", 7770);
        SetStringProp(tugSo, "_clientAddress", "127.0.0.1");
        SetStringProp(tugSo, "_ipv4BindAddress", "0.0.0.0");
        SetBoolProp(tugSo, "_enableIpv6", false);
        tugSo.ApplyModifiedPropertiesWithoutUndo();

        SerializedObject bayouSo = new SerializedObject(bayou);
        SetIntProp(bayouSo, "_port", 7770);
        SetBoolProp(bayouSo, "_useWss", false);
        SetStringProp(bayouSo, "_clientAddress", "127.0.0.1");
        bayouSo.ApplyModifiedPropertiesWithoutUndo();

        multipass.GlobalServerActions = true;
        SerializedObject mpSo = new SerializedObject(multipass);
        SerializedProperty transportsProp = mpSo.FindProperty("_transports");
        if (transportsProp != null)
        {
            transportsProp.ClearArray();
            transportsProp.InsertArrayElementAtIndex(0);
            transportsProp.GetArrayElementAtIndex(0).objectReferenceValue = tugboat;
            transportsProp.InsertArrayElementAtIndex(1);
            transportsProp.GetArrayElementAtIndex(1).objectReferenceValue = bayou;
        }
        SerializedProperty clientTransportProp = mpSo.FindProperty("_clientTransport");
        if (clientTransportProp != null)
            clientTransportProp.objectReferenceValue = tugboat;
        mpSo.ApplyModifiedPropertiesWithoutUndo();

        transportMgr.Transport = multipass;
        SerializedObject tmSo = new SerializedObject(transportMgr);
        SerializedProperty tmTransportProp = tmSo.FindProperty("Transport");
        if (tmTransportProp != null) tmTransportProp.objectReferenceValue = multipass;
        tmSo.ApplyModifiedPropertiesWithoutUndo();

        SerializedObject srvSo = new SerializedObject(serverMgr);
        SetBoolProp(srvSo, "_startOnHeadless", false);
        SetBoolProp(srvSo, "_changeFrameRate", true);
        SetIntProp(srvSo, "_frameRate", 60);
        srvSo.ApplyModifiedPropertiesWithoutUndo();

        SerializedObject cliSo = new SerializedObject(clientMgr);
        SetBoolProp(cliSo, "_changeFrameRate", false);
        cliSo.ApplyModifiedPropertiesWithoutUndo();

        SerializedObject timeSo = new SerializedObject(timeMgr);
        SetIntProp(timeSo, "_tickRate", 30);
        timeSo.ApplyModifiedPropertiesWithoutUndo();

        playerSpawner.SetPlayerPrefab(playerPrefab);
        SerializedObject psSo = new SerializedObject(playerSpawner);
        SerializedProperty prefabProp = psSo.FindProperty("_playerPrefab");
        if (prefabProp != null) prefabProp.objectReferenceValue = playerPrefab;
        psSo.ApplyModifiedPropertiesWithoutUndo();

        SerializedObject statsSo = new SerializedObject(statsMgr);
        SerializedProperty trafficProp = statsSo.FindProperty("_networkTraffic");
        if (trafficProp != null)
        {
            SerializedProperty modeProp = trafficProp.FindPropertyRelative("_enableMode");
            if (modeProp != null) modeProp.enumValueIndex = 1;
            SerializedProperty updClient = trafficProp.FindPropertyRelative("_updateClient");
            if (updClient != null) updClient.boolValue = true;
            SerializedProperty updServer = trafficProp.FindPropertyRelative("_updateServer");
            if (updServer != null) updServer.boolValue = true;
        }
        statsSo.ApplyModifiedPropertiesWithoutUndo();
    }

    private static void PopulateArenaScene(NetworkObject playerPrefab, Sprite circleSprite, Sprite ringSprite, Sprite squareSprite)
    {
        // 1. Main Camera (orthographic 2D, fits PC 16:9 and Android/iOS widescreen)
        GameObject camGo = new GameObject("Main Camera");
        camGo.tag = "MainCamera";
        Camera cam = camGo.AddComponent<Camera>();
        cam.transform.position = new Vector3(0f, 0f, -10f);
        cam.orthographic = true;
        cam.orthographicSize = 7.2f;
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0.12f, 0.12f, 0.16f, 1f);
        camGo.AddComponent<AudioListener>();

        // 2. Sunlit Arena Floor + Perimeter Walls
        GameObject arenaGo = new GameObject("Arena");
        CreateVisualSprite("SunlitFloor", arenaGo.transform, Vector2.zero, new Vector2(23f, 13f),
            new Color(0.95f, 0.88f, 0.72f, 1f), -10, squareSprite);

        // Subtle center divider line
        CreateVisualSprite("CenterDivider", arenaGo.transform, Vector2.zero, new Vector2(0.08f, 13f),
            new Color(0.55f, 0.48f, 0.38f, 0.35f), -9, squareSprite);

        // Walls
        CreateWall("WallTop", arenaGo.transform, new Vector2(0f, 6.75f), new Vector2(24f, 0.5f), squareSprite);
        CreateWall("WallBottom", arenaGo.transform, new Vector2(0f, -6.75f), new Vector2(24f, 0.5f), squareSprite);
        CreateWall("WallLeft", arenaGo.transform, new Vector2(-11.75f, 0f), new Vector2(0.5f, 14f), squareSprite);
        CreateWall("WallRight", arenaGo.transform, new Vector2(11.75f, 0f), new Vector2(0.5f, 14f), squareSprite);

        // 3. Shadow Zones (Safe for Shadow Orb, Dangerous for Light Orb!)
        GameObject shadowsParent = new GameObject("ShadowZones");
        CreateShadowZone("LeftShadowSanctuary", shadowsParent.transform, new Vector2(-7.5f, 0f), new Vector2(5.2f, 8.8f), squareSprite);
        CreateShadowZone("TopMidShadow", shadowsParent.transform, new Vector2(-1.6f, 3.6f), new Vector2(4.2f, 2.6f), squareSprite);
        CreateShadowZone("BottomMidShadow", shadowsParent.transform, new Vector2(-1.6f, -3.6f), new Vector2(4.2f, 2.6f), squareSprite);
        CreateShadowZone("RightUpperShadowPocket", shadowsParent.transform, new Vector2(4.5f, 3.4f), new Vector2(3.0f, 2.2f), squareSprite);
        CreateShadowZone("RightLowerShadowPocket", shadowsParent.transform, new Vector2(4.5f, -3.4f), new Vector2(3.0f, 2.2f), squareSprite);

        // 4. FishNet NetworkManager (Dedicated Server Ready: Multipass = Tugboat UDP 7770 + Bayou WebSocket TCP 7770)
        GameObject nmGo = new GameObject("NetworkManager");
        nmGo.AddComponent<NetworkManager>();
        ServerManager serverMgr = GetOrAdd<ServerManager>(nmGo);
        GetOrAdd<ClientManager>(nmGo);
        TransportManager transportMgr = GetOrAdd<TransportManager>(nmGo);
        TimeManager timeMgr = GetOrAdd<TimeManager>(nmGo);
        GetOrAdd<FishNet.Managing.Scened.SceneManager>(nmGo);
        GetOrAdd<ObserverManager>(nmGo);
        StatisticsManager statsMgr = GetOrAdd<StatisticsManager>(nmGo);
        Multipass multipass = GetOrAdd<Multipass>(nmGo);
        Tugboat tugboat = GetOrAdd<Tugboat>(nmGo);
        Bayou bayou = GetOrAdd<Bayou>(nmGo);
        PlayerSpawner playerSpawner = GetOrAdd<PlayerSpawner>(nmGo);
        GetOrAdd<DedicatedServerBootstrap>(nmGo);
        GetOrAdd<LatencyTestController>(nmGo);

        SerializedObject tugSo = new SerializedObject(tugboat);
        SetIntProp(tugSo, "_port", 7770);
        SetStringProp(tugSo, "_clientAddress", "127.0.0.1");
        SetStringProp(tugSo, "_ipv4BindAddress", "0.0.0.0");
        SetBoolProp(tugSo, "_enableIpv6", false);
        tugSo.ApplyModifiedPropertiesWithoutUndo();

        SerializedObject bayouSo = new SerializedObject(bayou);
        SetIntProp(bayouSo, "_port", 7770);
        SetBoolProp(bayouSo, "_useWss", false);
        SetStringProp(bayouSo, "_clientAddress", "127.0.0.1");
        bayouSo.ApplyModifiedPropertiesWithoutUndo();

        multipass.GlobalServerActions = true;
        SerializedObject mpSo = new SerializedObject(multipass);
        SerializedProperty transportsProp = mpSo.FindProperty("_transports");
        if (transportsProp != null)
        {
            transportsProp.ClearArray();
            transportsProp.InsertArrayElementAtIndex(0);
            transportsProp.GetArrayElementAtIndex(0).objectReferenceValue = tugboat;
            transportsProp.InsertArrayElementAtIndex(1);
            transportsProp.GetArrayElementAtIndex(1).objectReferenceValue = bayou;
        }
        SerializedProperty clientTransportProp = mpSo.FindProperty("_clientTransport");
        if (clientTransportProp != null)
            clientTransportProp.objectReferenceValue = tugboat;
        mpSo.ApplyModifiedPropertiesWithoutUndo();

        transportMgr.Transport = multipass;
        SerializedObject tmSo = new SerializedObject(transportMgr);
        SerializedProperty tmTransportProp = tmSo.FindProperty("Transport");
        if (tmTransportProp != null) tmTransportProp.objectReferenceValue = multipass;
        tmSo.ApplyModifiedPropertiesWithoutUndo();

        SerializedObject srvSo = new SerializedObject(serverMgr);
        SetBoolProp(srvSo, "_startOnHeadless", false); // DedicatedServerBootstrap controls startup cleanly
        SetBoolProp(srvSo, "_changeFrameRate", true);
        SetIntProp(srvSo, "_frameRate", 60); // Keep cloud VPS CPU low & steady
        srvSo.ApplyModifiedPropertiesWithoutUndo();

        ClientManager clientMgr = GetOrAdd<ClientManager>(nmGo);
        SerializedObject cliSo = new SerializedObject(clientMgr);
        SetBoolProp(cliSo, "_changeFrameRate", false);
        cliSo.ApplyModifiedPropertiesWithoutUndo();

        SerializedObject timeSo = new SerializedObject(timeMgr);
        SetIntProp(timeSo, "_tickRate", 30);
        timeSo.ApplyModifiedPropertiesWithoutUndo();

        playerSpawner.SetPlayerPrefab(playerPrefab);
        SerializedObject psSo = new SerializedObject(playerSpawner);
        SerializedProperty prefabProp = psSo.FindProperty("_playerPrefab");
        if (prefabProp != null) prefabProp.objectReferenceValue = playerPrefab;
        psSo.ApplyModifiedPropertiesWithoutUndo();

        SerializedObject statsSo = new SerializedObject(statsMgr);
        SerializedProperty trafficProp = statsSo.FindProperty("_networkTraffic");
        if (trafficProp != null)
        {
            SerializedProperty modeProp = trafficProp.FindPropertyRelative("_enableMode");
            if (modeProp != null) modeProp.enumValueIndex = 1;
            SerializedProperty updClient = trafficProp.FindPropertyRelative("_updateClient");
            if (updClient != null) updClient.boolValue = true;
            SerializedProperty updServer = trafficProp.FindPropertyRelative("_updateServer");
            if (updServer != null) updServer.boolValue = true;
        }
        statsSo.ApplyModifiedPropertiesWithoutUndo();

        // 5. GameState Scene NetworkObject
        GameObject gsGo = new GameObject("GameState");
        gsGo.AddComponent<NetworkObject>();
        gsGo.AddComponent<NetworkGameState>();

        // 6. EclipseGoal Scene NetworkObject
        GameObject goalGo = new GameObject("EclipseGoal");
        goalGo.AddComponent<NetworkObject>();
        NetworkTransform goalNt = goalGo.AddComponent<NetworkTransform>();
        ConfigureNetworkTransform(goalNt, clientAuthoritative: false, interpolation: 2);
        goalGo.AddComponent<NetworkEclipseGoal>();
        SpriteRenderer goalSr = goalGo.AddComponent<SpriteRenderer>();
        goalSr.sprite = ringSprite;
        goalSr.color = new Color(1f, 0.80f, 0.15f, 1f);
        goalSr.sortingOrder = 3;
        goalGo.transform.localScale = new Vector3(1.1f, 1.1f, 1f);

        // 7. Synced Patrolling Hazards (Bright kills Shadow, Dark kills Light!)
        Sprite ratSprite = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/Ates/Sprites/enemy_rat.png");
        Sprite rabbitSprite = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/Ates/Sprites/Rabbit.png");
        if (ratSprite == null) ratSprite = circleSprite;
        if (rabbitSprite == null) rabbitSprite = circleSprite;

        CreatePatrolHazard("BrightPatrol_Top", true, ratSprite,
            new[] { new Vector2(-4.5f, 1.4f), new Vector2(1.5f, 1.4f) }, 3.2f);
        CreatePatrolHazard("DarkPatrol_Bottom", false, ratSprite,
            new[] { new Vector2(4.5f, -1.4f), new Vector2(-1.5f, -1.4f) }, 3.2f);
        CreatePatrolHazard("BrightRabbit_Mid", true, rabbitSprite,
            new[] { new Vector2(0f, -4.8f), new Vector2(0f, 4.8f) }, 2.6f);
        CreatePatrolHazard("DarkRabbit_Right", false, rabbitSprite,
            new[] { new Vector2(6.5f, -4.4f), new Vector2(6.5f, 4.4f) }, 2.8f);

        // 8. Cross-Platform HUD & EventSystem
        GameObject hudGo = new GameObject("MultiplayerHud");
        MultiplayerHud hud = hudGo.AddComponent<MultiplayerHud>();
        hud.allowListenHostButton = false; // Part A: Dedicated Server

        GameObject esGo = new GameObject("EventSystem");
        esGo.AddComponent<EventSystem>();
        esGo.AddComponent<StandaloneInputModule>();
    }

    private static void CreatePatrolHazard(string name, bool isBright, Sprite sprite, Vector2[] waypoints, float speed)
    {
        GameObject go = new GameObject(name);
        go.transform.position = new Vector3(waypoints[0].x, waypoints[0].y, 0f);
        go.AddComponent<NetworkObject>();
        NetworkTransform nt = go.AddComponent<NetworkTransform>();
        ConfigureNetworkTransform(nt, clientAuthoritative: false, interpolation: 2);

        NetworkPatrolHazard hazard = go.AddComponent<NetworkPatrolHazard>();
        hazard.isBrightHazard = isBright;
        hazard.waypoints = waypoints;
        hazard.moveSpeed = speed;

        GameObject visual = new GameObject("Sprite");
        visual.transform.SetParent(go.transform, false);
        visual.transform.localScale = new Vector3(0.85f, 0.85f, 1f);
        SpriteRenderer sr = visual.AddComponent<SpriteRenderer>();
        sr.sprite = sprite;
        sr.sortingOrder = 12;
        sr.color = isBright ? new Color(1f, 0.98f, 0.85f, 1f) : new Color(0.14f, 0.10f, 0.22f, 1f);
        hazard.spriteRenderer = sr;
    }

    private static void CreateShadowZone(string name, Transform parent, Vector2 pos, Vector2 size, Sprite squareSprite)
    {
        GameObject go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.position = new Vector3(pos.x, pos.y, 0f);
        go.transform.localScale = new Vector3(size.x, size.y, 1f);

        SpriteRenderer sr = go.AddComponent<SpriteRenderer>();
        sr.sprite = squareSprite;
        sr.color = new Color(0.11f, 0.12f, 0.22f, 0.72f);
        sr.sortingOrder = -5;

        BoxCollider2D col = go.AddComponent<BoxCollider2D>();
        col.isTrigger = true;
        go.AddComponent<NetworkShadowArea>();
    }

    private static void CreateWall(string name, Transform parent, Vector2 pos, Vector2 size, Sprite squareSprite)
    {
        GameObject go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.position = new Vector3(pos.x, pos.y, 0f);
        go.transform.localScale = new Vector3(size.x, size.y, 1f);
        int wallLayer = LayerMask.NameToLayer("Walls");
        if (wallLayer >= 0) go.layer = wallLayer;

        SpriteRenderer sr = go.AddComponent<SpriteRenderer>();
        sr.sprite = squareSprite;
        sr.color = new Color(0.22f, 0.20f, 0.26f, 1f);
        sr.sortingOrder = 2;

        go.AddComponent<BoxCollider2D>();
    }

    private static void CreateVisualSprite(string name, Transform parent, Vector2 pos, Vector2 size, Color color, int order, Sprite sprite)
    {
        GameObject go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.position = new Vector3(pos.x, pos.y, 0f);
        go.transform.localScale = new Vector3(size.x, size.y, 1f);
        SpriteRenderer sr = go.AddComponent<SpriteRenderer>();
        sr.sprite = sprite;
        sr.color = color;
        sr.sortingOrder = order;
    }

    private static void EnsureSceneNetworkObjectIds()
    {
        MethodInfo reserialize = typeof(NetworkObject).GetMethod("ReserializeEditorSetValues", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        MethodInfo createSceneId = typeof(NetworkObject).GetMethod("CreateSceneId", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

        ulong nextId = 200001UL;
        foreach (NetworkObject nob in Object.FindObjectsByType<NetworkObject>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (nob == null || !nob.gameObject.scene.IsValid()) continue;
            nob.gameObject.SetActive(true);
            try
            {
                reserialize?.Invoke(nob, new object[] { true, true });
                createSceneId?.Invoke(nob, new object[] { true });
            }
            catch { }

            SerializedObject so = new SerializedObject(nob);
            SetBoolProp(so, "WasActiveDuringEdit", true);
            SetBoolProp(so, "WasActiveDuringEdit_Set1", true);
            SerializedProperty idProp = so.FindProperty("SceneId");
            if (idProp != null && idProp.ulongValue == 0UL)
                idProp.ulongValue = nextId++;
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(nob);
        }
    }

    private static void AddSceneToBuildSettings(string path, bool makeFirst)
    {
        var list = new System.Collections.Generic.List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
        list.RemoveAll(s => s.path == path);
        if (makeFirst)
            list.Insert(0, new EditorBuildSettingsScene(path, true));
        else
            list.Add(new EditorBuildSettingsScene(path, true));
        EditorBuildSettings.scenes = list.ToArray();
    }

    private static void ConfigureNetworkTransform(NetworkTransform nt, bool clientAuthoritative, ushort interpolation)
    {
        SerializedObject so = new SerializedObject(nt);
        SetBoolProp(so, "_clientAuthoritative", clientAuthoritative);
        SetBoolProp(so, "_sendToOwner", true);
        SetIntProp(so, "_interpolation", interpolation);
        SetBoolProp(so, "_synchronizePosition", true);
        SetBoolProp(so, "_synchronizeRotation", false);
        SetBoolProp(so, "_synchronizeScale", false);
        so.ApplyModifiedPropertiesWithoutUndo();
    }

    private static void SetPrefabAssetPathHash(NetworkObject nob, ulong hash)
    {
        SerializedObject so = new SerializedObject(nob);
        SerializedProperty p = so.FindProperty("<AssetPathHash>k__BackingField");
        if (p != null)
        {
            p.ulongValue = hash;
            so.ApplyModifiedPropertiesWithoutUndo();
        }
    }

    private static void EnsureDirectory(string path)
    {
        if (!Directory.Exists(path))
            Directory.CreateDirectory(path);
    }

    private static T GetOrAdd<T>(GameObject go) where T : Component
    {
        T c = go.GetComponent<T>();
        return c != null ? c : go.AddComponent<T>();
    }

    private static void SetBoolProp(SerializedObject so, string name, bool val)
    {
        SerializedProperty p = so.FindProperty(name);
        if (p != null) p.boolValue = val;
    }

    private static void SetIntProp(SerializedObject so, string name, int val)
    {
        SerializedProperty p = so.FindProperty(name);
        if (p != null) p.intValue = val;
    }

    private static void SetStringProp(SerializedObject so, string name, string val)
    {
        SerializedProperty p = so.FindProperty(name);
        if (p != null) p.stringValue = val;
    }
}
#endif
