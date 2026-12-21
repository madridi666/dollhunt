// وين الدمية؟ (Doll Hunt) - v1.9 (tap Lulu from any distance; animated intro; hints step by step; 3-minute rounds) (new look: Fredoka font, Lulu, bright blue/green, pink doll, confetti): one phone, pass-and-play.
// The hider scans the room, taps a spot to hide the doll, then hands the phone over.
// The seeker searches with the camera. On LiDAR devices (iPhone/iPad Pro) the doll is truly hidden
// behind furniture (real occlusion). Other devices: the doll only shows up when you are very close
// ("hot and cold" mode). The phone buzzes faster and the doll giggles louder as you get closer.
//
// Needs a Unity project made from the "AR Mobile" template (AR Foundation + ARKit already set up).

using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;

public class DollHunt : MonoBehaviour
{
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void AutoStart()
    {
        if (FindAnyObjectByType<DollHunt>() == null)
            new GameObject("DollHunt").AddComponent<DollHunt>();
    }

    // ---------- Settings ----------
    const float MaxFindDistance = 10f;   // she can be caught from up to this far (meters), once she's on screen
    const float NoLidarShow = 1.2f;      // without LiDAR the doll only appears this close
    const float PassTime = 5f;           // black screen while the phone is handed over
    const float DollHeight = 0.28f;      // a small doll, about 28 cm

    enum Mode { Intro, Menu, Hide, Pass, Seek, Found, Locked, Gate }
    int gateA, gateB, gateAnswer; int[] gateChoices = new int[3];
    Mode mode = Mode.Intro;   // the game opens with a short animated intro
    float introT;
    int introStep;

    Camera cam;
    ARRaycastManager raycaster;
    AROcclusionManager occlusion;
    ARPlaneManager planes;
    readonly List<ARRaycastHit> hits = new List<ARRaycastHit>();

    Transform doll, dollVisual;
    Collider dollCollider;
    AudioSource dollVoice, ui;
    AudioClip giggleClip, foundClip, placeClip, tickClip;
    AudioClip[] voiceLines;   // 0 far away, 1 getting closer, 2 very close, 3 right here
    int lastLevel = -1;
    float lastVoice;
    bool muted;

    float passTimer, seekTime, best, nextBuzz, nextGiggle, foundAnim;
    bool lidar;
    string msg = "";
    float msgTimer;

    GUIStyle bigStyle;

    // =====================================================================
    void Awake()
    {
        Application.targetFrameRate = 60;
        Screen.orientation = ScreenOrientation.Portrait;
        arMode = 0;   // the game is all English now
        best = PlayerPrefs.GetFloat("dh_best", 0f);
        DollStore.Boot();
        DollStore.OnMessage = m => ShowMsg(m, 3f);
        muted = PlayerPrefs.GetInt("dh_mute", 0) == 1;
        AudioListener.volume = muted ? 0f : 1f;
    }

    void Start()
    {
        cam = Camera.main;
        var origin = FindAnyObjectByType<Unity.XR.CoreUtils.XROrigin>();
        GameObject host = origin != null ? origin.gameObject : gameObject;
        raycaster = FindAnyObjectByType<ARRaycastManager>();
        if (raycaster == null) raycaster = host.AddComponent<ARRaycastManager>();
        planes = FindAnyObjectByType<ARPlaneManager>();
        if (planes == null) planes = host.AddComponent<ARPlaneManager>();
        planes.requestedDetectionMode = PlaneDetectionMode.Horizontal | PlaneDetectionMode.Vertical;

        if (cam != null)
        {
            // the occlusion manager is placed on the camera in the editor (DollSetup), so the
            // camera background knows it from the start; adding it here is only a fallback
            occlusion = cam.GetComponent<AROcclusionManager>();
            if (occlusion == null) occlusion = cam.gameObject.AddComponent<AROcclusionManager>();
            occlusion.requestedEnvironmentDepthMode = EnvironmentDepthMode.Best;
            occlusion.requestedOcclusionPreferenceMode = OcclusionPreferenceMode.PreferEnvironmentOcclusion;
            occlusion.requestedHumanDepthMode = HumanSegmentationDepthMode.Fastest;
            occlusion.requestedHumanStencilMode = HumanSegmentationStencilMode.Fastest;
        }
        HideTemplateStuff();
        MakeDoll();
        MakeAudio();
    }

    // The "AR Mobile" template comes with its own demo (menus, tap-to-place objects).
    // Turn it off so only our game runs.
    void HideTemplateStuff()
    {
        var off = new HashSet<string> { "ARTemplateMenuManager", "GoalManager", "ObjectSpawner",
            "ARInteractorSpawnTrigger", "ARContactSpawnTrigger" };
        foreach (var mb in FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            if (mb != null && off.Contains(mb.GetType().Name)) mb.enabled = false;
        foreach (var c in FindObjectsByType<Canvas>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            if (c != null && c.isRootCanvas) c.gameObject.SetActive(false);
    }

    // show the found surfaces only while hiding (they would give the doll away while seeking)
    void ShowPlanes(bool on)
    {
        if (planes == null) return;
        foreach (var p in planes.trackables)
            if (p != null && p.gameObject.activeSelf != on) p.gameObject.SetActive(on);
    }

    // LiDAR = the phone can measure real depth, so furniture hides the doll
    bool HasLidar()
    {
        if (occlusion == null || occlusion.descriptor == null) return false;
        return occlusion.descriptor.environmentDepthImageSupported == Supported.Supported;
    }

    // =====================================================================
    // The doll (made of simple shapes: a cute girl doll with a pink dress)
    // =====================================================================
    static Material baseMat;
    Material Mat(Color c)
    {
        // a real material file in Resources keeps its shader in the iPhone build (no pink doll)
        if (baseMat == null) baseMat = Resources.Load<Material>("DollBase");
        if (baseMat == null)
        {
            var tmp = GameObject.CreatePrimitive(PrimitiveType.Cube);
            baseMat = tmp.GetComponent<Renderer>().sharedMaterial;
            Destroy(tmp);
        }
        var m = new Material(baseMat);
        m.color = c;
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
        if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0.35f);
        return m;
    }

    Transform Part(PrimitiveType t, Transform parent, Vector3 pos, Vector3 scale, Material m, Vector3 euler = default)
    {
        var g = GameObject.CreatePrimitive(t);
        Destroy(g.GetComponent<Collider>());
        g.transform.SetParent(parent, false);
        g.transform.localPosition = pos;
        g.transform.localScale = scale;
        g.transform.localRotation = Quaternion.Euler(euler);
        g.GetComponent<Renderer>().sharedMaterial = m;
        return g.transform;
    }

    void MakeDoll()
    {
        doll = new GameObject("Doll").transform;
        dollVisual = new GameObject("Visual").transform;
        dollVisual.SetParent(doll, false);
        float k = DollHeight / 1f;   // build 1 unit tall, then scale
        dollVisual.localScale = Vector3.one * k;

        var dress = Mat(Hex(0xFF7EB6));
        var skin = Mat(Hex(0xF6C9A8));
        var hair = Mat(Hex(0x8A4B2F));
        var clip = Mat(Hex(0xFFD23F));
        var blush = Mat(Hex(0xFF9EC5));
        var mouth = Mat(Hex(0x2B1F4A));
        var eye = Mat(Hex(0x2B1F4A));
        var white = Mat(Color.white);
        var shoe = Mat(new Color(0.85f, 0.1f, 0.3f));

        Part(PrimitiveType.Cylinder, dollVisual, new Vector3(0, 0.3f, 0), new Vector3(0.42f, 0.2f, 0.42f), dress);       // skirt
        Part(PrimitiveType.Capsule, dollVisual, new Vector3(0, 0.5f, 0), new Vector3(0.26f, 0.16f, 0.22f), dress);       // body
        Part(PrimitiveType.Cube, dollVisual, new Vector3(0, 0.55f, 0.11f), new Vector3(0.14f, 0.06f, 0.02f), white);    // collar
        Part(PrimitiveType.Sphere, dollVisual, new Vector3(0, 0.78f, 0), new Vector3(0.34f, 0.34f, 0.32f), skin);        // head
        Part(PrimitiveType.Sphere, dollVisual, new Vector3(0, 0.84f, -0.03f), new Vector3(0.37f, 0.33f, 0.35f), hair);   // hair
        Part(PrimitiveType.Sphere, dollVisual, new Vector3(-0.18f, 0.93f, -0.03f), new Vector3(0.14f, 0.14f, 0.14f), hair); // hair buns
        Part(PrimitiveType.Sphere, dollVisual, new Vector3(0.18f, 0.93f, -0.03f), new Vector3(0.14f, 0.14f, 0.14f), hair);
        Part(PrimitiveType.Sphere, dollVisual, new Vector3(0, 0.735f, 0.158f), new Vector3(0.07f, 0.025f, 0.02f), mouth);  // smile
        Part(PrimitiveType.Sphere, dollVisual, new Vector3(-0.06f, 0.79f, 0.15f), new Vector3(0.05f, 0.06f, 0.03f), eye); // eyes
        Part(PrimitiveType.Sphere, dollVisual, new Vector3(0.06f, 0.79f, 0.15f), new Vector3(0.05f, 0.06f, 0.03f), eye);
        Part(PrimitiveType.Sphere, dollVisual, new Vector3(-0.1f, 0.75f, 0.14f), new Vector3(0.05f, 0.03f, 0.02f), blush); // cheeks
        Part(PrimitiveType.Sphere, dollVisual, new Vector3(0.1f, 0.75f, 0.14f), new Vector3(0.05f, 0.03f, 0.02f), blush);
        Part(PrimitiveType.Capsule, dollVisual, new Vector3(-0.17f, 0.48f, 0), new Vector3(0.07f, 0.12f, 0.07f), skin, new Vector3(0, 0, 25)); // arms
        Part(PrimitiveType.Capsule, dollVisual, new Vector3(0.17f, 0.48f, 0), new Vector3(0.07f, 0.12f, 0.07f), skin, new Vector3(0, 0, -25));
        Part(PrimitiveType.Capsule, dollVisual, new Vector3(-0.07f, 0.1f, 0), new Vector3(0.08f, 0.1f, 0.08f), skin);   // legs
        Part(PrimitiveType.Capsule, dollVisual, new Vector3(0.07f, 0.1f, 0), new Vector3(0.08f, 0.1f, 0.08f), skin);
        Part(PrimitiveType.Sphere, dollVisual, new Vector3(-0.07f, 0.02f, 0.03f), new Vector3(0.1f, 0.06f, 0.14f), shoe); // shoes
        Part(PrimitiveType.Sphere, dollVisual, new Vector3(0.07f, 0.02f, 0.03f), new Vector3(0.1f, 0.06f, 0.14f), shoe);
        Part(PrimitiveType.Sphere, dollVisual, new Vector3(0.14f, 0.99f, 0.05f), new Vector3(0.07f, 0.07f, 0.07f), clip);  // yellow hair clip

        var box = doll.gameObject.AddComponent<BoxCollider>();
        box.center = new Vector3(0, DollHeight * 0.5f, 0);
        box.size = new Vector3(DollHeight * 0.8f, DollHeight * 1.1f, DollHeight * 0.8f);   // a bit bigger: easy to tap
        dollCollider = box;

        dollVoice = doll.gameObject.AddComponent<AudioSource>();
        // "I'm here!" comes a little from the doll's side (left/right); its loudness is set
        // by hand from the distance, so the 3D fall-off is kept out of the way
        dollVoice.spatialBlend = 0.5f;
        dollVoice.pitch = 1.3f;   // higher and a bit faster: the recorded woman's voice sounds like a little girl
        dollVoice.rolloffMode = AudioRolloffMode.Linear;
        dollVoice.minDistance = 20f;
        dollVoice.maxDistance = 30f;
        doll.gameObject.SetActive(false);
    }

    // =====================================================================
    // Sounds made in code
    // =====================================================================
    void MakeAudio()
    {
        ui = gameObject.AddComponent<AudioSource>();
        LoadVoices();
        const float TAU = Mathf.PI * 2f;
        // giggle: three quick rising "hee" notes
        giggleClip = Clip(0.6f, t =>
        {
            float seg = t % 0.18f;
            int n = (int)(t / 0.18f);
            float f = 900f + n * 120f + 260f * Mathf.Sin(TAU * 9f * seg);
            return seg < 0.13f ? Mathf.Sin(TAU * f * t) * Mathf.Sin(Mathf.PI * seg / 0.13f) * 0.5f : 0f;
        });
        foundClip = Clip(0.9f, t =>
        {
            float f = t < 0.15f ? 523f : t < 0.3f ? 659f : t < 0.45f ? 784f : 1046f;
            return Mathf.Sin(TAU * f * t) * Mathf.Exp(-(t % 0.15f) * 6f) * 0.5f;
        });
        placeClip = Clip(0.25f, t => Mathf.Sin(TAU * (500f + 800f * t) * t) * Mathf.Exp(-t * 10f) * 0.6f);
        tickClip = Clip(0.08f, t => Mathf.Sin(TAU * 1000f * t) * Mathf.Exp(-t * 50f) * 0.7f);
    }

    // one recorded file (Resources/DollVoices) holds the 4 sentences back to back; cut it in 4
    void LoadVoices()
    {
        var all = Resources.Load<AudioClip>("DollVoices");
        if (all == null || all.loadState == AudioDataLoadState.Failed) return;
        float[] starts = { 0f, 1.959184f, 3.84f, 5.564082f, all.length };
        int ch = all.channels, hz = all.frequency;
        var data = new float[all.samples * ch];
        if (!all.GetData(data, 0)) return;
        voiceLines = new AudioClip[4];
        for (int i = 0; i < 4; i++)
        {
            int a = Mathf.Clamp(Mathf.RoundToInt(starts[i] * hz), 0, all.samples);
            int b = Mathf.Clamp(Mathf.RoundToInt(starts[i + 1] * hz), a + 1, all.samples);
            var part = new float[(b - a) * ch];
            System.Array.Copy(data, a * ch, part, 0, part.Length);
            voiceLines[i] = AudioClip.Create("line" + i, b - a, ch, hz, false);
            voiceLines[i].SetData(part, 0);
        }
    }

    AudioClip Clip(float len, System.Func<float, float> f)
    {
        const int rate = 44100;
        int n = Mathf.CeilToInt(rate * len);
        var d = new float[n];
        for (int i = 0; i < n; i++) d[i] = Mathf.Clamp(f(i / (float)rate), -1f, 1f);
        var c = AudioClip.Create("c", n, 1, rate, false);
        c.SetData(d, 0);
        return c;
    }

    void Buzz()
    {
#if UNITY_IOS || UNITY_ANDROID
        Handheld.Vibrate();
#endif
    }

    void ShowMsg(string m, float t = 2f) { msg = m; msgTimer = t; }

    // =====================================================================
    // Update
    // =====================================================================
    void Update()
    {
        // keep the screen awake while a round is on (hiding, passing, searching); normal auto-lock on the menus
        int wantSleep = (mode == Mode.Hide || mode == Mode.Pass || mode == Mode.Seek || mode == Mode.Found)
            ? SleepTimeout.NeverSleep : SleepTimeout.SystemSetting;
        if (Screen.sleepTimeout != wantSleep) Screen.sleepTimeout = wantSleep;
        if (cam == null) cam = Camera.main;
        if (msgTimer > 0f) msgTimer -= Time.deltaTime;
        if (!lidar && HasLidar()) lidar = true;

        Vector2? tap = null;
        var ptr = Pointer.current;
        if (ptr != null && ptr.press.wasPressedThisFrame) tap = ptr.position.ReadValue();

        switch (mode)
        {
            case Mode.Hide: UpdateHide(tap); break;
            case Mode.Pass:
                passTimer -= Time.deltaTime;
                if (passTimer <= 0f) StartSeek();
                break;
            case Mode.Seek: UpdateSeek(tap); break;
            case Mode.Found:
                foundAnim += Time.deltaTime;
                dollVisual.localPosition = new Vector3(0, Mathf.Abs(Mathf.Sin(foundAnim * 8f)) * DollHeight * 0.4f, 0);
                dollVisual.localRotation = Quaternion.Euler(0, foundAnim * 360f, 0);
                break;
        }
    }

    void UpdateHide(Vector2? tap)
    {
        if (tap == null || cam == null) return;
        // ignore taps on the buttons at the bottom
        if (tap.Value.y < Screen.height * 0.2f) return;
        if (!raycaster.Raycast(tap.Value, hits, TrackableType.PlaneWithinPolygon | TrackableType.PlaneEstimated | TrackableType.FeaturePoint))
        {
            ShowMsg("Move the phone around slowly so it can see the room");
            return;
        }
        Pose pose = hits[0].pose;
        // the doll stands up straight and looks at the room
        Vector3 look = cam.transform.position - pose.position;
        look.y = 0f;
        Quaternion rot = look.sqrMagnitude > 0.0001f ? Quaternion.LookRotation(look) : Quaternion.identity;

        var old = doll.GetComponent<ARAnchor>();
        if (old != null) Destroy(old);
        doll.SetPositionAndRotation(pose.position, rot);
        doll.gameObject.SetActive(true);
        doll.gameObject.AddComponent<ARAnchor>();    // keeps the doll glued to that real spot
        ui.PlayOneShot(placeClip, 0.8f);
        ShowMsg("Doll hidden! Tap again to move her");
    }

    // hints come step by step, so the child really has to search first
    const float VoiceAfter = 30f, BarAfter = 60f, GiveUpAfter = 120f, TimeLimit = 180f, HintPenalty = 10f, HintLength = 8f;
    float hintUntil = -1f;      // a hint shows the voice and the bar until this seekTime
    bool timeUp;
    bool HintOn => seekTime < hintUntil;
    bool VoiceOn => seekTime >= VoiceAfter || HintOn;
    bool BarOn => seekTime >= BarAfter || HintOn;

    void GiveUp(bool byTime)
    {
        dollVisual.gameObject.SetActive(true);
        DollStore.CountRound();
        mode = Mode.Found;
        foundAnim = 0f;
        seekTime = -1f;
        newBest = false;
        timeUp = byTime;
        if (byTime) ui.PlayOneShot(tickClip, 1f);
    }

    void StartSeek()
    {
        hintUntil = -1f;
        timeUp = false;
        mode = Mode.Seek;
        ShowPlanes(false);
        seekTime = 0f;
        nextBuzz = Time.time + 1f;
        nextGiggle = Time.time + 3f;
        lastLevel = -1;
        ShowMsg("Find the doll!", 2.5f);
    }

    void UpdateSeek(Vector2? tap)
    {
        seekTime += Time.deltaTime;
        ShowPlanes(false);
        if (seekTime >= TimeLimit) { GiveUp(true); return; }
        float d = Distance();

        // without LiDAR the doll can't hide behind furniture, so it only shows up very close
        bool visible = lidar || d < NoLidarShow;
        if (dollVisual.gameObject.activeSelf != visible) dollVisual.gameObject.SetActive(visible);

        // hot and cold: buzz and giggle more often as you get closer
        if (Time.time > nextBuzz)
        {
            float gap = Mathf.Lerp(0.25f, 2.5f, Mathf.Clamp01((d - 0.5f) / 5f));
            nextBuzz = Time.time + gap;
            if (d < 4f && VoiceOn) Buzz();
        }
        // the doll talks: the sentence changes with the distance (same steps as the bar),
        // and her voice gets louder as you get closer
        int level = d < 1f ? 3 : d < 2.5f ? 2 : d < 4.5f ? 1 : 0;
        bool changed = level != lastLevel && Time.time - lastVoice > 2f;
        if (!VoiceOn)
        {
            // before the hints start: only a little giggle now and then, so they know she's there
            if (Time.time > nextGiggle)
            {
                nextGiggle = Time.time + Random.Range(10f, 14f);
                dollVoice.PlayOneShot(giggleClip, 0.25f);
            }
            lastLevel = -1;
        }
        else if (Time.time > nextGiggle || changed)
        {
            float far = Mathf.Clamp01((d - 0.5f) / 5f);
            float vol = Mathf.Lerp(1f, 0.25f, far);
            nextGiggle = Time.time + Mathf.Lerp(3f, 5f, far) + Random.Range(0f, 1f);
            lastLevel = level;
            lastVoice = Time.time;
            bubbleText = voiceTexts[level]; bubbleT = 2.6f;
            if (voiceLines != null) dollVoice.PlayOneShot(voiceLines[level], vol);
            else dollVoice.PlayOneShot(giggleClip, vol * 0.4f);
        }

        if (tap == null || cam == null) return;
        // see her on the screen + tap her = caught, from any distance (even on the ceiling).
        // The tap counts if it lands on her, or close to her on the screen (she is small when far away).
        if (!visible || d > MaxFindDistance) return;
        Ray r = cam.ScreenPointToRay(tap.Value);
        bool onHer = dollCollider.Raycast(r, out RaycastHit hit, MaxFindDistance + 1f);
        if (!onHer)
        {
            Vector3 sp = cam.WorldToScreenPoint(doll.position + Vector3.up * DollHeight * 0.5f);
            onHer = sp.z > 0f && Vector2.Distance(new Vector2(sp.x, sp.y), tap.Value) < Screen.width * 0.09f;
        }
        if (onHer) Found();
    }

    float Distance()
    {
        if (cam == null) return 99f;
        Vector3 a = cam.transform.position, b = doll.position + Vector3.up * DollHeight * 0.5f;
        return Vector3.Distance(a, b);
    }

    void Found()
    {
        DollStore.CountRound();
        mode = Mode.Found;
        foundAnim = 0f;
        dollVisual.gameObject.SetActive(true);
        ui.PlayOneShot(foundClip, 1f);
        Buzz();
        newBest = best > 0f && seekTime < best;
        if (best <= 0f || seekTime < best)
        {
            best = seekTime;
            PlayerPrefs.SetFloat("dh_best", best);
            PlayerPrefs.Save();
        }
    }

    void ResetGame()
    {
        var a = doll.GetComponent<ARAnchor>();
        if (a != null) Destroy(a);
        doll.gameObject.SetActive(false);
        dollVisual.localPosition = Vector3.zero;
        dollVisual.localRotation = Quaternion.identity;
        dollVisual.gameObject.SetActive(true);
        ShowPlanes(true);
        mode = Mode.Menu;
    }

    // =====================================================================
    // Screen: the look from the "Doll Hunt game screens" design
    // (Fredoka font, deep purple, pink buttons, Lulu the doll). Sizes are in design points:
    // the design is 390 points wide, P() turns them into real pixels for this phone.
    // =====================================================================
    // simple, clear colours: blue background, green buttons, red for "hot" (the doll stays pink)
    static readonly Color cBg = Hex(0x1E88E5), cInk = Hex(0x102A43), cPink = Hex(0x2ECC71), cPinkDark = Hex(0x1E9E55),
        cTitle = Color.white, cSoft = Hex(0xE3F2FD), cMuted = Hex(0xD6EAFB), cCream = Hex(0xFFFFFF),
        cYellow = Color.white, cYellowSoft = Hex(0xFFFFFF), cGreen = Hex(0x2ECC71),
        cPurple = Hex(0x64B5F6), cBlob2 = Hex(0x64B5F6), cPanel = new Color(0.063f, 0.165f, 0.263f, 0.9f);
    static readonly Color[] levelColors = { Hex(0x64B5F6), Hex(0x2ECC71), Hex(0xFFA726), Hex(0xFF4757) };
    static readonly string[] levelWords = { "Far", "Getting closer", "Close", "Very close!" };
    static readonly string[] voiceTexts = { "\u201CI'm far away!\u201D", "\u201CYou're getting closer!\u201D", "\u201CYou're very close!\u201D", "\u201CI'm right here!\u201D" };

    // ease-out with a little overshoot, for things that pop into place
    static float Back(float x) { float c = 1.7f; x -= 1f; return 1f + (c + 1f) * x * x * x + c * x * x; }

    static Color Hex(int h) => new Color(((h >> 16) & 255) / 255f, ((h >> 8) & 255) / 255f, (h & 255) / 255f);
    static Color A(Color c, float a) { c.a = a; return c; }

    Font font600, font700;
    Texture2D luluWave, luluCheer, icSoundOn, icSoundOff, icTimer, icCheck, texRays, texSofa, texPeek, texMag;
    readonly Dictionary<int, GUIStyle> styleCache = new Dictionary<int, GUIStyle>();
    string bubbleText = ""; float bubbleT;
    bool newBest;
    Vector4[] confetti;   // x (0..1), start y (0..1), speed, spin
    Color[] confettiColor;

    float S => Screen.width / 390f;            // design point -> pixels
    float P(float v) => v * S;

    void Styles()
    {
        if (font600 != null || bigStyle != null) return;
        font600 = Resources.Load<Font>("Fredoka-600");
        font700 = Resources.Load<Font>("Fredoka-700");
        luluWave = Resources.Load<Texture2D>("LuluWave");
        luluCheer = Resources.Load<Texture2D>("LuluCheer");
        icSoundOn = Resources.Load<Texture2D>("IconSoundOn");
        icSoundOff = Resources.Load<Texture2D>("IconSoundOff");
        icTimer = Resources.Load<Texture2D>("IconTimer");
        icCheck = Resources.Load<Texture2D>("IconCheck");
        texRays = Resources.Load<Texture2D>("Rays");
        texSofa = Resources.Load<Texture2D>("Sofa");
        texPeek = Resources.Load<Texture2D>("LuluPeek");
        texMag = Resources.Load<Texture2D>("Magnifier");
        bigStyle = new GUIStyle(GUI.skin.label);   // marks "loaded"
        var cols = new[] { Hex(0xFF7EB6), Hex(0xFF4757), cGreen, Color.white, Hex(0xFFD23F) };
        confetti = new Vector4[40]; confettiColor = new Color[40];
        for (int i = 0; i < 40; i++)
        {
            confetti[i] = new Vector4(Random.value, Random.value, Random.Range(0.12f, 0.3f), Random.Range(-200f, 200f));
            confettiColor[i] = cols[i % cols.Length];
        }
    }

    GUIStyle St(float size, bool bold, TextAnchor align = TextAnchor.MiddleCenter, bool wrap = true)
    {
        int px = Mathf.RoundToInt(P(size));
        int key = px * 16 + (bold ? 8 : 0) + (int)align * 2 + (wrap ? 1 : 0);
        if (!styleCache.TryGetValue(key, out var st))
        {
            st = new GUIStyle(GUI.skin.label)
            {
                font = bold ? (font700 != null ? font700 : null) : (font600 != null ? font600 : null),
                fontSize = px, alignment = align, wordWrap = wrap, clipping = TextClipping.Overflow,
                fontStyle = (bold && font700 == null) ? FontStyle.Bold : FontStyle.Normal
            };
            st.padding = new RectOffset(0, 0, 0, 0);
            styleCache[key] = st;
        }
        return st;
    }

    // a filled rounded box (design points)
    void Box(float x, float y, float w, float h, Color c, float radius)
    {
        GUI.DrawTexture(new Rect(P(x), P(y), P(w), P(h)), Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0, c, 0, P(radius));
    }

    void Label(float x, float y, float w, float h, string t, float size, Color c, bool bold = false, TextAnchor align = TextAnchor.MiddleCenter)
    {
        var st = St(size, bold, align);
        st.normal.textColor = c;
        GUI.Label(new Rect(P(x), P(y), P(w), P(h)), t, st);
    }

    void Img(Texture2D t, float x, float y, float w, float h, Color? tint = null)
    {
        if (t == null) return;
        GUI.DrawTexture(new Rect(P(x), P(y), P(w), P(h)), t, ScaleMode.ScaleToFit, true, 0, tint ?? Color.white, 0, 0);
    }

    bool PressedIn(Rect r)
    {
        var ptr = Pointer.current;
        if (ptr == null || !ptr.press.isPressed) return false;
        Vector2 p = ptr.position.ReadValue();
        p.y = Screen.height - p.y;
        return r.Contains(p);
    }

    // the big pink button with its darker "step" underneath
    bool BigButton(float x, float y, float w, float h, string t, Color face, Color shadow, Color text)
    {
        var r = new Rect(P(x), P(y), P(w), P(h));
        bool down = PressedIn(r);
        float off = down ? 5f : 0f;
        Box(x, y + 8, w, h, shadow, h / 2);
        Box(x, y + off, w, h, face, h / 2);
        Label(x, y + off, w, h, t, h >= 70 ? 30 : 22, text, true);
        return GUI.Button(r, GUIContent.none, GUIStyle.none);
    }

    // a quiet outlined pill button
    bool GhostButton(float x, float y, float w, float h, string t, Color line, Color text)
    {
        var r = new Rect(P(x), P(y), P(w), P(h));
        float a = PressedIn(r) ? 0.25f : 0f;
        GUI.DrawTexture(r, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0, A(Color.white, a), 0, P(h / 2));
        GUI.DrawTexture(r, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0, line, P(2), P(h / 2));
        Label(x, y, w, h, t, 16, text);
        return GUI.Button(r, GUIContent.none, GUIStyle.none);
    }

    bool RoundIcon(float x, float y, float size, Texture2D icon, Color bg)
    {
        var r = new Rect(P(x), P(y), P(size), P(size));
        Box(x, y, size, size, PressedIn(r) ? A(bg, Mathf.Min(1f, bg.a + 0.2f)) : bg, size / 2);
        Img(icon, x + size * 0.25f, y + size * 0.25f, size * 0.5f, size * 0.5f);
        return GUI.Button(r, GUIContent.none, GUIStyle.none);
    }

    void Pill(float cx, float y, string t, Color bg, Color text, float size = 14)
    {
        var st = St(size, false, TextAnchor.MiddleCenter, false);
        float w = st.CalcSize(new GUIContent(t)).x / S + 28;
        Box(cx - w / 2, y, w, size + 20, bg, (size + 20) / 2);
        Label(cx - w / 2, y, w, size + 20, t, size, text);
    }

    float PillWidth(string t, float size = 14) => St(size, false, TextAnchor.MiddleCenter, false).CalcSize(new GUIContent(t)).x / S + 28;

    void FullBg()
    {
        GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0, cBg, 0, 0);
    }

    void SoundButton(float topY)
    {
        if (RoundIcon(390 - 24 - 44, topY, 44, muted ? icSoundOff : icSoundOn, muted ? A(Hex(0xFF4757), 0.95f) : A(cInk, 0.35f)))
        {
            muted = !muted;
            AudioListener.volume = muted ? 0f : 1f;
            PlayerPrefs.SetInt("dh_mute", muted ? 1 : 0);
            PlayerPrefs.Save();
        }
    }

    void Toast(float y)
    {
        if (msgTimer <= 0f || string.IsNullOrEmpty(msg)) return;
        var st = St(16, false);
        float w = 330, h = st.CalcHeight(new GUIContent(msg), P(w - 32)) / S + 24;
        Box(30, y, w, h, A(cInk, 0.88f), 18);
        Label(46, y, w - 32, h, msg, 16, cCream);
    }

    void OnGUI()
    {
        Styles();
        float H = Screen.height / S;                                   // screen height in design points
        float top = (Screen.height - Screen.safeArea.yMax) / S + 12;   // under the notch
        float bot = H - Screen.safeArea.y / S - 24;                    // above the home bar
        float t = Time.time;

        switch (mode)
        {
            case Mode.Intro:
            {
                // ~4.5 s: Lulu runs in, dives behind the sofa, the magnifier comes looking,
                // and the title drops in. A tap skips it. It ends on the exact home-screen layout.
                introT += Time.deltaTime;
                float it = introT;
                FullBg();
                float sceneY = Mathf.Max(top + 310, H * 0.42f);
                {
                    var piv = new Vector2(P(195), P(sceneY));
                    GUIUtility.RotateAroundPivot(t * 8f, piv);
                    float rs = Mathf.SmoothStep(0.3f, 1f, Mathf.Clamp01(it / 0.8f));
                    Img(texRays, 195 - 520 * rs, sceneY - 520 * rs, 1040 * rs, 1040 * rs);
                    GUI.matrix = Matrix4x4.identity;
                }
                // sofa slides up from the bottom (0.3 - 0.9 s)
                float sofaK = Back(Mathf.Clamp01((it - 0.3f) / 0.6f));
                float sofaY = Mathf.LerpUnclamped(H + 40, sceneY, sofaK);
                // Lulu runs in from the left (0 - 1.4 s), hops, then dives behind the sofa (1.4 - 1.9 s)
                if (it < 1.9f)
                {
                    float run = Mathf.SmoothStep(0, 1, Mathf.Clamp01(it / 1.3f));
                    float lx = Mathf.Lerp(-200, 195 - 75, run);
                    float hop = Mathf.Abs(Mathf.Sin(it * 11f)) * 18f * (1f - run * 0.6f);
                    float dive = Mathf.SmoothStep(0, 1, Mathf.Clamp01((it - 1.4f) / 0.5f));
                    float ly = sceneY - 150 - hop + dive * 170;
                    Img(luluWave, lx, ly, 150, 185);
                    if (introStep == 0) { introStep = 1; dollVoice.PlayOneShot(giggleClip, 0.5f); }
                }
                else
                {
                    if (introStep == 1) { introStep = 2; ui.PlayOneShot(placeClip, 0.9f); }
                    // after hiding, she peeks once
                    float pk = Mathf.Clamp01((it - 2.3f) / 0.25f) * (1f - Mathf.Clamp01((it - 3.3f) / 0.3f));
                    Img(texPeek, 195 - 80, Mathf.Lerp(sceneY - 22, sceneY - 128, Mathf.SmoothStep(0, 1, pk)), 160, 150);
                }
                Img(texSofa, 45, sofaY, 300, 160);
                // magnifier swoops in from the right (2.0 - 2.8 s)
                if (it > 2.0f)
                {
                    float mk = Back(Mathf.Clamp01((it - 2.0f) / 0.8f));
                    float mx = Mathf.LerpUnclamped(460, 195 + Mathf.Sin(t * 1.2f) * 120f, mk), my = sceneY + 30;
                    var piv = new Vector2(P(mx), P(my));
                    GUIUtility.RotateAroundPivot((1f - mk) * 40f, piv);
                    Img(texMag, mx - 48, my - 48, 96, 96);
                    GUI.matrix = Matrix4x4.identity;
                }
                // title drops in with a bounce (2.9 - 3.6 s), then the tagline pops (3.6 s)
                if (it > 2.9f)
                {
                    if (introStep == 2) { introStep = 3; ui.PlayOneShot(tickClip, 1f); }
                    float tk = Back(Mathf.Clamp01((it - 2.9f) / 0.6f));
                    float ty = Mathf.LerpUnclamped(top - 120, top + 58, tk);
                    var piv = new Vector2(P(195), P(ty + 32));
                    GUIUtility.RotateAroundPivot(-3f + (1f - tk) * 12f, piv);
                    for (int i = 0; i < 8; i++)
                    {
                        float a = i * Mathf.PI / 4f;
                        Label(Mathf.Cos(a) * 3.5f, ty + Mathf.Sin(a) * 3.5f + 2, 390, 66, "DOLL HUNT", 60, cInk, true);
                    }
                    Label(0, ty, 390, 66, "DOLL HUNT", 60, Color.white, true);
                    GUI.matrix = Matrix4x4.identity;
                }
                if (it > 3.6f) Pill(195, top + 140, "Can you find Lulu?", Hex(0xFFD23F), cInk, 18);
                Label(0, bot - 30, 390, 30, "Tap to skip", 13, A(cMuted, 0.8f));

                bool skip = Event.current.type == EventType.MouseDown;
                if (it > 4.4f || skip) { mode = Mode.Menu; if (skip) Event.current.Use(); }
                break;
            }

            case Mode.Menu:
            {
                FullBg();
                float sceneY = Mathf.Max(top + 310, H * 0.42f);           // top of the sofa
                // turning sun rays behind everything
                {
                    var piv = new Vector2(P(195), P(sceneY));
                    GUIUtility.RotateAroundPivot(t * 8f, piv);
                    Img(texRays, 195 - 520, sceneY - 520, 1040, 1040);
                    GUI.matrix = Matrix4x4.identity;
                }
                SoundButton(top);

                // the title: big, white, dark outline, gently wobbling
                {
                    var piv = new Vector2(P(195), P(top + 90));
                    GUIUtility.RotateAroundPivot(-3f + Mathf.Sin(t * 1.7f) * 1.5f, piv);
                    for (int i = 0; i < 8; i++)
                    {
                        float a = i * Mathf.PI / 4f;
                        Label(Mathf.Cos(a) * 3.5f, top + 58 + Mathf.Sin(a) * 3.5f + 2, 390, 66, "DOLL HUNT", 60, cInk, true);
                    }
                    Label(0, top + 58, 390, 66, "DOLL HUNT", 60, Color.white, true);
                    GUI.matrix = Matrix4x4.identity;
                }
                Pill(195, top + 140, "Can you find Lulu?", Hex(0xFFD23F), cInk, 18);

                // the scene: Lulu keeps peeking out from behind the sofa
                float cyc = t % 3.4f;
                float up = Mathf.SmoothStep(0, 1, Mathf.Clamp01((cyc - 0.5f) / 0.25f)) * (1f - Mathf.SmoothStep(0, 1, Mathf.Clamp01((cyc - 2.3f) / 0.3f)));
                float peekY = Mathf.Lerp(sceneY - 22, sceneY - 128, up);
                Box(60, sceneY + 150, 270, 22, A(cInk, 0.25f), 11);                 // floor shadow
                Img(texPeek, 195 - 80, peekY, 160, 150);
                Img(texSofa, 45, sceneY, 300, 160);
                // the magnifying glass sweeps across, looking for her
                {
                    float mx = 195 + Mathf.Sin(t * 1.2f) * 120f, my = sceneY + 30 + Mathf.Sin(t * 2.4f) * 12f;
                    var piv = new Vector2(P(mx), P(my));
                    GUIUtility.RotateAroundPivot(Mathf.Sin(t * 1.2f) * 12f, piv);
                    Img(texMag, mx - 48, my - 48, 96, 96);
                    GUI.matrix = Matrix4x4.identity;
                }

                float pillsY = sceneY + 186;
                string a1 = best > 0f ? "Best time: " + Mathf.CeilToInt(best) + " sec" : null;
                int left = Mathf.Max(0, DollStore.FreeRounds - DollStore.RoundsPlayed);
                string a2 = DollStore.TestMode ? "TEST MODE: unlimited" : DollStore.Unlocked ? null : left > 0 ? left + (left == 1 ? " free round left today" : " free rounds left today") : "New free rounds tomorrow";
                float w1 = a1 != null ? PillWidth(a1) : 0, w2 = a2 != null ? PillWidth(a2) : 0;
                float gap = (a1 != null && a2 != null) ? 10 : 0, x0 = 195 - (w1 + w2 + gap) / 2;
                if (a1 != null) Pill(x0 + w1 / 2, pillsY, a1, A(cInk, 0.4f), cCream);
                if (a2 != null) Pill(x0 + w1 + gap + w2 / 2, pillsY, a2, A(cInk, 0.4f), Color.white);

                // a big PLAY button that gently pulses
                float pulse = 1f + 0.035f * Mathf.Sin(t * 4.5f);
                float bw = 300 * pulse, bh = 74 * pulse;
                if (BigButton(195 - bw / 2, bot - 118 - (bh - 74) / 2, bw, bh, "PLAY", cPink, cPinkDark, cInk))
                {
                    if (DollStore.MustPay) { mode = Mode.Locked; break; }
                    mode = Mode.Hide;
                    ShowMsg("Walk around the room, then tap where you want to hide her", 4f);
                }
                string note = lidar ? "Your phone can hide her behind furniture" : "She appears when you get close";
                var nst = St(14, false, TextAnchor.MiddleLeft, false);
                float nw = nst.CalcSize(new GUIContent(note)).x / S;
                Img(icCheck, 195 - (nw + 26) / 2, bot - 22, 18, 18, lidar ? cGreen : Color.white);
                Label(195 - (nw + 26) / 2 + 26, bot - 26, nw + 4, 26, note, 14, cMuted, false, TextAnchor.MiddleLeft);
                break;
            }

            case Mode.Locked:
            {
                FullBg();
                Box(-80, top + 70, 320, 320, A(cPurple, 0.45f), 160);
                Img(luluWave, 195 - 70, top + 30 + Mathf.Sin(t * 2.1f) * 5f, 140, 172);
                Label(0, top + 214, 390, 50, "Unlock Doll Hunt", 38, cTitle, true);
                Label(30, top + 262, 330, 70, "That's today's free rounds!\nCome back tomorrow, or play all you want now.", 17, cSoft);
                string[] perks = { "Unlimited rounds", "One payment, yours forever", "No ads, ever" };
                for (int i = 0; i < perks.Length; i++)
                {
                    float y = top + 336 + i * 40;
                    Box(70, y, 28, 28, A(cGreen, 0.2f), 14);
                    Img(icCheck, 75, y + 5, 18, 18, cGreen);
                    Label(110, y, 240, 28, perks[i], 18, cCream, false, TextAnchor.MiddleLeft);
                }
                if (DollStore.Unlocked) { mode = Mode.Menu; break; }
                if (DollStore.Busy) Label(0, bot - 150, 390, 40, "Please wait...", 20, cCream);
                else
                {
                    if (BigButton(28, bot - 176, 334, 64, "Unlock - " + DollStore.I.Price, cPink, cPinkDark, cInk))
                    {
                        // parent gate: Apple asks for it before a purchase in a kids' app
                        gateA = Random.Range(3, 10); gateB = Random.Range(3, 10); gateAnswer = gateA + gateB;
                        int correct = Random.Range(0, 3), step = Random.Range(2, 5);
                        for (int i = 0; i < 3; i++) gateChoices[i] = gateAnswer + (i - correct) * step;
                        mode = Mode.Gate;
                    }
                    if (GUI.Button(new Rect(P(95), P(bot - 92), P(200), P(36)), GUIContent.none, GUIStyle.none)) DollStore.I.Restore();
                    Label(95, bot - 92, 200, 36, "Restore Purchase", 15, cMuted);
                }
                if (GhostButton(135, bot - 48, 120, 44, "Back", A(Color.white, 0.25f), cCream)) mode = Mode.Menu;
                break;
            }

            case Mode.Gate:
            {
                FullBg();
                Label(0, top + 90, 390, 36, "Grown-ups only", 26, cYellow, true);
                Label(30, top + 128, 330, 28, "Ask a grown-up to answer", 16, cMuted);
                Label(0, top + 190, 390, 70, "What is " + gateA + " + " + gateB + " ?", 44, cCream, true);
                for (int i = 0; i < 3; i++)
                    if (BigButton(95, top + 300 + i * 92, 200, 64, gateChoices[i].ToString(), cCream, Hex(0xBBDEFB), cInk))
                    {
                        mode = Mode.Locked;
                        if (gateChoices[i] == gateAnswer) DollStore.I.Buy();
                        else ShowMsg("Wrong answer", 2f);
                    }
                if (GhostButton(135, bot - 48, 120, 44, "Back", A(Color.white, 0.25f), cCream)) mode = Mode.Locked;
                break;
            }

            case Mode.Hide:
            {
                var st = St(16, false);
                string tip = doll.gameObject.activeSelf ? "Happy with this spot? Pass the phone!" : "Tap where you want to hide Lulu";
                float h = st.CalcHeight(new GUIContent(tip), P(250)) / S + 22;
                Box(20, top, 286, Mathf.Max(44, h), A(cInk, 0.8f), 22);
                Label(38, top, 250, Mathf.Max(44, h), tip, 16, cCream);
                SoundButton(top);
                if (doll.gameObject.activeSelf && BigButton(28, bot - 124, 334, 64, "Done! Pass the phone", cPink, cPinkDark, cInk))
                {
                    mode = Mode.Pass;
                    passTimer = PassTime;
                    ui.PlayOneShot(tickClip, 1f);
                }
                if (GhostButton(135, bot - 46, 120, 44, "Back", A(Color.white, 0.6f), cCream)) ResetGame();
                break;
            }

            case Mode.Pass:
            {
                // dark screen so the seeker can't see where the doll is
                FullBg();
                Label(30, H * 0.28f, 330, 80, "Pass the phone\nto the seeker", 28, cCream, true);
                float pulse = 1f + 0.05f * Mathf.Sin(t * 6f);
                float d = 150 * pulse;
                Box(195 - d / 2, H * 0.47f - d / 2 + 30, d, d, A(cPink, 0.2f), d / 2);
                Box(195 - 60, H * 0.47f - 30, 120, 120, cPink, 60);
                Label(0, H * 0.47f - 30, 390, 120, Mathf.CeilToInt(passTimer).ToString(), 64, cInk, true);
                Label(30, H * 0.72f, 330, 30, "No peeking!", 18, cMuted);
                break;
            }

            case Mode.Seek:
            {
                // time left (3 minutes per round); red in the last 30 seconds
                float leftT = Mathf.Max(0f, TimeLimit - seekTime);
                int secs = Mathf.CeilToInt(leftT);
                string tm = (secs / 60) + ":" + (secs % 60).ToString("00");
                bool hurry = leftT <= 30f;
                Box(20, top, 112, 44, hurry ? A(Hex(0xFF4757), 0.9f) : A(cInk, 0.8f), 22);
                Img(icTimer, 36, top + 12, 20, 20, hurry ? Color.white : Hex(0xFFD23F));
                Label(62, top, 64, 44, tm, 20, cCream, true, TextAnchor.MiddleLeft);
                SoundButton(top);

                if (bubbleT > 0f)
                {
                    bubbleT -= Time.deltaTime;
                    float pop = Mathf.Clamp01((2.6f - bubbleT) * 6f);
                    var bs = St(20, true, TextAnchor.MiddleCenter, false);
                    float bw = Mathf.Min(350, bs.CalcSize(new GUIContent(bubbleText)).x / S + 44);
                    float bw2 = bw * (0.9f + 0.1f * pop);
                    Box(195 - bw2 / 2 + 2, top + 98 + 6, bw2, 52, A(Color.black, 0.18f), 24);
                    Box(195 - bw2 / 2, top + 98, bw2, 52, A(cCream, Mathf.Min(1f, bubbleT * 2f)), 24);
                    Label(195 - bw2 / 2, top + 98, bw2, 52, bubbleText, 20, A(cInk, Mathf.Min(1f, bubbleT * 2f)), true);
                }

                float d = Distance();
                int lv = d < 1f ? 3 : d < 2.5f ? 2 : d < 4.5f ? 1 : 0;
                float py = bot - 78;
                if (BarOn)
                {
                    // a slim, see-through strip at the very bottom, so the camera view stays clear
                    Box(16, py, 358, 78, A(cInk, 0.45f), 24);
                    Label(34, py + 8, 200, 34, levelWords[lv], 22, levelColors[lv], true, TextAnchor.MiddleLeft);
                    float segW = (230 - 18) / 4f;
                    for (int i = 0; i < 4; i++)
                        Box(34 + i * (segW + 6), py + 50, segW, 9, i <= lv ? levelColors[i] : A(Color.white, 0.25f), 4.5f);
                }
                else
                {
                    // no hints yet: a hint button (it costs 10 seconds)
                    if (BigButton(105, py + 4, 180, 56, "Hint  +10s", Hex(0xFFD23F), Hex(0xD9A400), cInk))
                    {
                        seekTime += HintPenalty;
                        hintUntil = seekTime + HintLength;
                        nextGiggle = 0f;     // say where she is right away
                        lastLevel = -1;
                    }
                }
                if (seekTime >= GiveUpAfter && GhostButton(272, py + 17, 90, 44, "Give up", A(Color.white, 0.5f), cCream))
                    GiveUp(false);
                break;
            }

            case Mode.Found:
            {
                if (seekTime < 0f)
                {
                    // gave up: keep the camera view so they can see where she was
                    float py = bot - 170;
                    Box(20, py, 350, 170, cPanel, 28);
                    Label(0, py + 18, 390, 44, timeUp ? "Time's up!" : "Here she is!", 32, cYellow, true);
                    Label(0, py + 58, 390, 24, "Look where Lulu was hiding", 15, cMuted);
                    if (BigButton(48, py + 92, 294, 58, "Play Again", cPink, cPinkDark, cInk)) ResetGame();
                    break;
                }
                GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0, A(cBg, 0.94f), 0, 0);
                // confetti
                if (confetti != null)
                    for (int i = 0; i < confetti.Length; i++)
                    {
                        var c = confetti[i];
                        float y = ((c.y + foundAnim * c.z) % 1.1f) * H - 20;
                        float x = c.x * 390 + Mathf.Sin(foundAnim * 2f + i) * 10;
                        var piv = new Vector2(P(x + 5), P(y + 9));
                        GUIUtility.RotateAroundPivot(c.w * foundAnim + i * 37, piv);
                        Box(x, y, 10, 18, confettiColor[i], 3);
                        GUI.matrix = Matrix4x4.identity;
                    }
                Label(0, top + 60, 390, 60, "You found her!", 46, cYellow, true);
                Label(0, top + 120, 390, 30, "in " + Mathf.CeilToInt(seekTime) + " seconds", 20, cSoft);
                float sw = Mathf.Sin(foundAnim * 7f) * 8f;
                var pv = new Vector2(P(195), P(top + 180 + 240));
                GUIUtility.RotateAroundPivot(sw, pv);
                Img(luluCheer, 195 - 98, top + 180, 196, 240);
                GUI.matrix = Matrix4x4.identity;
                if (newBest) Pill(195, top + 440, "New best time!", A(cInk, 0.4f), Color.white, 16);
                if (BigButton(28, bot - 72, 334, 64, "Play Again", cPink, cPinkDark, cInk)) ResetGame();
                break;
            }
        }

        if (mode != Mode.Pass) Toast(H * 0.42f);
    }

    // ---------- Arabic text: join the letters and write right-to-left (Unity's simple text can't do it alone) ----------
    static Dictionary<char, int> arIso;
    static int arMode = 0;   // 0 = as is (laptop), 2 = joined + reversed (iPhone)
    static readonly HashSet<char> arRightOnly = new HashSet<char>
        { 'آ', 'أ', 'ؤ', 'إ', 'ا', 'ة', 'د', 'ذ', 'ر', 'ز', 'و', 'ى' };

    static void InitAr()
    {
        if (arIso != null) return;
        arIso = new Dictionary<char, int>
        {
            {'ء',0xFE80},{'آ',0xFE81},{'أ',0xFE83},{'ؤ',0xFE85},{'إ',0xFE87},{'ئ',0xFE89},
            {'ا',0xFE8D},{'ب',0xFE8F},{'ة',0xFE93},{'ت',0xFE95},{'ث',0xFE99},{'ج',0xFE9D},
            {'ح',0xFEA1},{'خ',0xFEA5},{'د',0xFEA9},{'ذ',0xFEAB},{'ر',0xFEAD},{'ز',0xFEAF},
            {'س',0xFEB1},{'ش',0xFEB5},{'ص',0xFEB9},{'ض',0xFEBD},{'ط',0xFEC1},{'ظ',0xFEC5},
            {'ع',0xFEC9},{'غ',0xFECD},{'ف',0xFED1},{'ق',0xFED5},{'ك',0xFED9},{'ل',0xFEDD},
            {'م',0xFEE1},{'ن',0xFEE5},{'ه',0xFEE9},{'و',0xFEED},{'ى',0xFEEF},{'ي',0xFEF1}
        };
    }

    static bool ArDual(char c) => arIso.ContainsKey(c) && c != 'ء' && !arRightOnly.Contains(c);

    static string Ar(string s)
    {
        if (string.IsNullOrEmpty(s)) return s;
        bool has = false;
        foreach (char ch in s) if (ch >= '؀' && ch <= 'ۿ') { has = true; break; }
        if (!has) return s;
        if (arMode == 0) return s;
        InitAr();
        // drop harakat (shadda etc.) on the phone: the joined letter shapes can't carry them
        s = s.Replace("ّ", "").Replace("ِ", "").Replace("َ", "").Replace("ُ", "");
        if (s.IndexOf('\n') >= 0)
        {
            var lines = s.Split('\n');
            for (int i = 0; i < lines.Length; i++) lines[i] = Ar(lines[i]);
            return string.Join("\n", lines);
        }

        var shaped = new List<char>();
        for (int i = 0; i < s.Length; i++)
        {
            char ch = s[i];
            if (!arIso.TryGetValue(ch, out int iso)) { shaped.Add(ch); continue; }
            bool prev = i > 0 && ArDual(s[i - 1]);
            if (ch == 'ل' && i + 1 < s.Length)
            {
                int lig = 0;
                switch (s[i + 1])
                {
                    case 'ا': lig = 0xFEFB; break;
                    case 'أ': lig = 0xFEF7; break;
                    case 'إ': lig = 0xFEF9; break;
                    case 'آ': lig = 0xFEF5; break;
                }
                if (lig != 0) { shaped.Add((char)(lig + (prev ? 1 : 0))); i++; continue; }
            }
            bool next = i + 1 < s.Length && arIso.ContainsKey(s[i + 1]);
            int code = iso;
            if (ch != 'ء')
            {
                bool dual = ArDual(ch);
                if (prev && next && dual) code = iso + 3;
                else if (prev) code = iso + 1;
                else if (next && dual) code = iso + 2;
            }
            shaped.Add((char)code);
        }
        if (arMode == 1) return new string(shaped.ToArray());

        shaped.Reverse();
        var outc = shaped.ToArray();
        int k = 0;
        while (k < outc.Length)
        {
            if (IsLtr(outc[k]))
            {
                int start = k;
                while (k < outc.Length && (IsLtr(outc[k]) || ((outc[k] == ':' || outc[k] == '.' || outc[k] == '/') && k + 1 < outc.Length && IsLtr(outc[k + 1])))) k++;
                System.Array.Reverse(outc, start, k - start);
            }
            else k++;
        }
        return new string(outc);
    }

    static bool IsLtr(char c) => (c >= '0' && c <= '9') || (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || c == '+';
}
