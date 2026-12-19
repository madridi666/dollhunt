// وين الدمية؟ (Doll Hunt) - v1.1 (real occlusion, no pink doll, near/far): one phone, pass-and-play.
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
    const float FindDistance = 2.0f;     // you must be this close to catch the doll (meters)
    const float NoLidarShow = 1.2f;      // without LiDAR the doll only appears this close
    const float PassTime = 5f;           // black screen while the phone is handed over
    const float DollHeight = 0.28f;      // a small doll, about 28 cm

    enum Mode { Menu, Hide, Pass, Seek, Found }
    Mode mode = Mode.Menu;

    Camera cam;
    ARRaycastManager raycaster;
    AROcclusionManager occlusion;
    ARPlaneManager planes;
    readonly List<ARRaycastHit> hits = new List<ARRaycastHit>();

    Transform doll, dollVisual;
    Collider dollCollider;
    AudioSource dollVoice, ui;
    AudioClip giggleClip, foundClip, placeClip, tickClip;

    float passTimer, seekTime, best, nextBuzz, nextGiggle, foundAnim;
    bool lidar;
    string msg = "";
    float msgTimer;

    GUIStyle bigStyle, titleStyle, labelStyle, buttonStyle;

    // =====================================================================
    void Awake()
    {
        Application.targetFrameRate = 60;
        Screen.orientation = ScreenOrientation.Portrait;
        arMode = Application.isMobilePlatform ? 2 : 0;
        best = PlayerPrefs.GetFloat("dh_best", 0f);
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

        var dress = Mat(new Color(1f, 0.45f, 0.7f));
        var skin = Mat(new Color(1f, 0.82f, 0.68f));
        var hair = Mat(new Color(0.35f, 0.2f, 0.1f));
        var eye = Mat(new Color(0.1f, 0.1f, 0.15f));
        var white = Mat(Color.white);
        var shoe = Mat(new Color(0.85f, 0.1f, 0.3f));

        Part(PrimitiveType.Cylinder, dollVisual, new Vector3(0, 0.3f, 0), new Vector3(0.42f, 0.2f, 0.42f), dress);       // skirt
        Part(PrimitiveType.Capsule, dollVisual, new Vector3(0, 0.5f, 0), new Vector3(0.26f, 0.16f, 0.22f), dress);       // body
        Part(PrimitiveType.Cube, dollVisual, new Vector3(0, 0.55f, 0.11f), new Vector3(0.14f, 0.06f, 0.02f), white);    // collar
        Part(PrimitiveType.Sphere, dollVisual, new Vector3(0, 0.78f, 0), new Vector3(0.34f, 0.34f, 0.32f), skin);        // head
        Part(PrimitiveType.Sphere, dollVisual, new Vector3(0, 0.84f, -0.03f), new Vector3(0.37f, 0.33f, 0.35f), hair);   // hair
        Part(PrimitiveType.Sphere, dollVisual, new Vector3(-0.17f, 0.72f, -0.02f), new Vector3(0.12f, 0.2f, 0.12f), hair); // pigtails
        Part(PrimitiveType.Sphere, dollVisual, new Vector3(0.17f, 0.72f, -0.02f), new Vector3(0.12f, 0.2f, 0.12f), hair);
        Part(PrimitiveType.Sphere, dollVisual, new Vector3(-0.06f, 0.79f, 0.15f), new Vector3(0.05f, 0.06f, 0.03f), eye); // eyes
        Part(PrimitiveType.Sphere, dollVisual, new Vector3(0.06f, 0.79f, 0.15f), new Vector3(0.05f, 0.06f, 0.03f), eye);
        Part(PrimitiveType.Sphere, dollVisual, new Vector3(-0.1f, 0.74f, 0.14f), new Vector3(0.05f, 0.03f, 0.02f), dress); // cheeks
        Part(PrimitiveType.Sphere, dollVisual, new Vector3(0.1f, 0.74f, 0.14f), new Vector3(0.05f, 0.03f, 0.02f), dress);
        Part(PrimitiveType.Capsule, dollVisual, new Vector3(-0.17f, 0.48f, 0), new Vector3(0.07f, 0.12f, 0.07f), skin, new Vector3(0, 0, 25)); // arms
        Part(PrimitiveType.Capsule, dollVisual, new Vector3(0.17f, 0.48f, 0), new Vector3(0.07f, 0.12f, 0.07f), skin, new Vector3(0, 0, -25));
        Part(PrimitiveType.Capsule, dollVisual, new Vector3(-0.07f, 0.1f, 0), new Vector3(0.08f, 0.1f, 0.08f), skin);   // legs
        Part(PrimitiveType.Capsule, dollVisual, new Vector3(0.07f, 0.1f, 0), new Vector3(0.08f, 0.1f, 0.08f), skin);
        Part(PrimitiveType.Sphere, dollVisual, new Vector3(-0.07f, 0.02f, 0.03f), new Vector3(0.1f, 0.06f, 0.14f), shoe); // shoes
        Part(PrimitiveType.Sphere, dollVisual, new Vector3(0.07f, 0.02f, 0.03f), new Vector3(0.1f, 0.06f, 0.14f), shoe);
        Part(PrimitiveType.Cube, dollVisual, new Vector3(0, 0.98f, 0), new Vector3(0.16f, 0.06f, 0.05f), dress);         // bow

        var box = doll.gameObject.AddComponent<BoxCollider>();
        box.center = new Vector3(0, DollHeight * 0.5f, 0);
        box.size = new Vector3(DollHeight * 0.8f, DollHeight * 1.1f, DollHeight * 0.8f);   // a bit bigger: easy to tap
        dollCollider = box;

        dollVoice = doll.gameObject.AddComponent<AudioSource>();
        dollVoice.spatialBlend = 1f;          // the giggle comes from where the doll is
        dollVoice.rolloffMode = AudioRolloffMode.Linear;
        dollVoice.minDistance = 0.5f;
        dollVoice.maxDistance = 8f;
        doll.gameObject.SetActive(false);
    }

    // =====================================================================
    // Sounds made in code
    // =====================================================================
    void MakeAudio()
    {
        ui = gameObject.AddComponent<AudioSource>();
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
            ShowMsg("حرّك الجوال شوي عشان يتعرف على المكان");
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
        ShowMsg("هنا الدمية! تقدر تغير مكانها بلمسة ثانية");
    }

    void StartSeek()
    {
        mode = Mode.Seek;
        ShowPlanes(false);
        seekTime = 0f;
        nextBuzz = Time.time + 1f;
        nextGiggle = Time.time + 3f;
        ShowMsg("دوّر على الدمية!", 2.5f);
    }

    void UpdateSeek(Vector2? tap)
    {
        seekTime += Time.deltaTime;
        ShowPlanes(false);
        float d = Distance();

        // without LiDAR the doll can't hide behind furniture, so it only shows up very close
        bool visible = lidar || d < NoLidarShow;
        if (dollVisual.gameObject.activeSelf != visible) dollVisual.gameObject.SetActive(visible);

        // hot and cold: buzz and giggle more often as you get closer
        if (Time.time > nextBuzz)
        {
            float gap = Mathf.Lerp(0.25f, 2.5f, Mathf.Clamp01((d - 0.5f) / 5f));
            nextBuzz = Time.time + gap;
            if (d < 4f) Buzz();
        }
        if (Time.time > nextGiggle)
        {
            nextGiggle = Time.time + Random.Range(4f, 7f);
            dollVoice.PlayOneShot(giggleClip, 1f);
        }

        if (tap == null || cam == null) return;
        Ray r = cam.ScreenPointToRay(tap.Value);
        if (dollCollider.Raycast(r, out RaycastHit hit, 10f))
        {
            if (d > FindDistance) { ShowMsg("قرّب أكثر!"); return; }
            Found();
        }
    }

    float Distance()
    {
        if (cam == null) return 99f;
        Vector3 a = cam.transform.position, b = doll.position + Vector3.up * DollHeight * 0.5f;
        return Vector3.Distance(a, b);
    }

    void Found()
    {
        mode = Mode.Found;
        foundAnim = 0f;
        dollVisual.gameObject.SetActive(true);
        ui.PlayOneShot(foundClip, 1f);
        Buzz();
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
    // Screen
    // =====================================================================
    float U => Mathf.Min(Screen.width, Screen.height);

    void Styles()
    {
        if (bigStyle != null) return;
        bigStyle = new GUIStyle(GUI.skin.label) { fontSize = Mathf.RoundToInt(U * 0.075f), fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter, wordWrap = true };
        titleStyle = new GUIStyle(bigStyle) { fontSize = Mathf.RoundToInt(U * 0.13f) };
        labelStyle = new GUIStyle(bigStyle) { fontSize = Mathf.RoundToInt(U * 0.05f) };
        buttonStyle = new GUIStyle(GUI.skin.button) { fontSize = Mathf.RoundToInt(U * 0.065f), fontStyle = FontStyle.Bold };
    }

    void Shade(Rect r, Color c)
    {
        var o = GUI.color;
        GUI.color = c;
        GUI.DrawTexture(r, Texture2D.whiteTexture);
        GUI.color = o;
    }

    void Text(float y, string t, GUIStyle st, Color c)
    {
        t = Ar(t);
        var r = new Rect(20, y - st.fontSize, Screen.width - 40, st.fontSize * 2.4f);
        st.normal.textColor = new Color(0, 0, 0, 0.7f);
        GUI.Label(new Rect(r.x + 3, r.y + 3, r.width, r.height), t, st);
        st.normal.textColor = c;
        GUI.Label(r, t, st);
    }

    bool Button(float y, string t, Color c, float wScale = 0.8f)
    {
        float w = Screen.width * wScale, h = U * 0.16f;
        var o = GUI.backgroundColor;
        GUI.backgroundColor = c;
        bool hit = GUI.Button(new Rect((Screen.width - w) / 2f, y, w, h), Ar(t), buttonStyle);
        GUI.backgroundColor = o;
        return hit;
    }

    void OnGUI()
    {
        Styles();
        float W = Screen.width, H = Screen.height;
        float top = H - Screen.safeArea.yMax + 20f;
        float bottom = H - Screen.safeArea.y - U * 0.16f - 30f;

        switch (mode)
        {
            case Mode.Menu:
                Shade(new Rect(0, 0, W, H), new Color(0.35f, 0.1f, 0.45f, 0.75f));
                Text(H * 0.22f, "وين الدمية؟", titleStyle, new Color(1f, 0.8f, 0.95f));
                Text(H * 0.35f, "واحد يخبّي الدمية في البيت، والثاني يدوّر عليها بالكاميرا", labelStyle, Color.white);
                if (best > 0f) Text(H * 0.47f, "أسرع وقت: " + Mathf.CeilToInt(best) + " ثانية", labelStyle, new Color(1f, 0.9f, 0.4f));
                Text(H * 0.55f, lidar ? "جهازك يدعم الإخفاء الحقيقي ورا الأثاث" : "جهازك بدون LiDAR: الدمية تبان بس إذا قربت منها",
                    labelStyle, lidar ? new Color(0.5f, 1f, 0.6f) : new Color(1f, 0.8f, 0.5f));
                if (Button(H * 0.68f, "خبّي الدمية", new Color(1f, 0.5f, 0.8f)))
                {
                    mode = Mode.Hide;
                    ShowMsg("امشِ بالجوال في الغرفة، وبعدين المس المكان اللي تبي تخبي فيه", 4f);
                }
                break;

            case Mode.Hide:
                Shade(new Rect(0, 0, W, top + U * 0.2f), new Color(0, 0, 0, 0.4f));
                Text(top + U * 0.08f, "المس المكان اللي تبي تخبي فيه الدمية", labelStyle, Color.white);
                if (doll.gameObject.activeSelf && Button(bottom, "خلاص، سلّم الجوال", new Color(0.4f, 0.9f, 0.5f)))
                {
                    mode = Mode.Pass;
                    passTimer = PassTime;
                    ui.PlayOneShot(tickClip, 1f);
                }
                if (Button(bottom - U * 0.2f, "رجوع", Color.white, 0.4f)) ResetGame();
                break;

            case Mode.Pass:
                // black screen so the seeker can't see where the doll is
                Shade(new Rect(0, 0, W, H), Color.black);
                Text(H * 0.35f, "سلّم الجوال للي بيدوّر", bigStyle, Color.white);
                Text(H * 0.5f, Mathf.CeilToInt(passTimer).ToString(), titleStyle, new Color(1f, 0.8f, 0.95f));
                break;

            case Mode.Seek:
                Shade(new Rect(0, 0, W, top + U * 0.2f), new Color(0, 0, 0, 0.4f));
                Text(top + U * 0.08f, "الوقت: " + Mathf.FloorToInt(seekTime), bigStyle, Color.white);
                DrawHeat(bottom - U * 0.05f);
                if (Button(bottom + U * 0.05f, "استسلم", new Color(1f, 0.6f, 0.5f), 0.4f))
                {
                    dollVisual.gameObject.SetActive(true);
                    mode = Mode.Found;
                    foundAnim = 0f;
                    seekTime = -1f;
                }
                break;

            case Mode.Found:
                Shade(new Rect(0, H * 0.55f, W, H * 0.45f), new Color(0.35f, 0.1f, 0.45f, 0.8f));
                Text(H * 0.62f, seekTime < 0f ? "هذي مكانها!" : "لقيتها!", titleStyle, new Color(1f, 0.85f, 0.4f));
                if (seekTime >= 0f) Text(H * 0.72f, "في " + Mathf.CeilToInt(seekTime) + " ثانية", bigStyle, Color.white);
                if (Button(bottom, "جولة جديدة", new Color(1f, 0.5f, 0.8f))) ResetGame();
                break;
        }

        if (msgTimer > 0f && mode != Mode.Pass)
            Text(H * 0.42f, msg, labelStyle, Color.white);
    }

    // hot / cold bar
    void DrawHeat(float y)
    {
        float d = Distance();
        float heat = 1f - Mathf.Clamp01((d - 0.5f) / 5f);
        string word = d < 1f ? "قريب جداً!" : d < 2.5f ? "قريب" : d < 4.5f ? "بعيد شوي" : "بعيد";
        Color c = Color.Lerp(new Color(0.3f, 0.6f, 1f), new Color(1f, 0.25f, 0.15f), heat);
        float w = Screen.width * 0.8f, h = U * 0.05f, x = (Screen.width - w) / 2f;
        Shade(new Rect(x, y - h * 2.6f, w, h), new Color(0, 0, 0, 0.5f));
        Shade(new Rect(x, y - h * 2.6f, w * Mathf.Max(0.05f, heat), h), c);
        Text(y - h * 4.2f, word, bigStyle, c);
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
