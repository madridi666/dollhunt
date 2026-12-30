// Doll Hunt - in-app purchase: one-time "Full Game" unlock (non-consumable), Unity IAP 4.x.
// App Store Connect product id must be exactly: com.faisalalshamsi.dollhunt.full
using System;
using UnityEngine;
using UnityEngine.Purchasing;
using UnityEngine.Purchasing.Extension;

public class DollStore : MonoBehaviour, IDetailedStoreListener
{
    public const string FullId = "com.faisalalshamsi.dollhunt.full";
    public const int FreeRounds = 3;   // per day

    public static DollStore I;
    public static bool Unlocked => PlayerPrefs.GetInt("dh_full", 0) == 1;
    // free rounds are counted per day: tomorrow there are 3 new ones
    static string Today => DateTime.Now.ToString("yyyy-MM-dd");

    // The count is also kept in the iPhone Keychain, which survives deleting the app,
    // so reinstalling does not give 3 new free rounds. The bigger of the two counts wins.
#if UNITY_IOS && !UNITY_EDITOR
    [System.Runtime.InteropServices.DllImport("__Internal")] static extern string DollKeychainGet(string key);
    [System.Runtime.InteropServices.DllImport("__Internal")] static extern void DollKeychainSet(string key, string value);
#else
    static string DollKeychainGet(string key) => null;
    static void DollKeychainSet(string key, string value) { }
#endif
    static int KeychainRounds()
    {
        try
        {
            string v = DollKeychainGet("rounds");            // "yyyy-MM-dd|count"
            if (string.IsNullOrEmpty(v)) return 0;
            var parts = v.Split('|');
            return parts.Length == 2 && parts[0] == Today && int.TryParse(parts[1], out int n) ? n : 0;
        }
        catch { return 0; }
    }

    public static int RoundsPlayed
    {
        get
        {
            int local = PlayerPrefs.GetString("dh_day", "") == Today ? PlayerPrefs.GetInt("dh_rounds", 0) : 0;
            return Math.Max(local, KeychainRounds());
        }
    }
    // TEST MODE: unlimited rounds for testing on TestFlight.
    // MUST be set back to false before the version sent to App Store review.
    public const bool TestMode = false;  // store build: 3 free rounds a day
    public static bool MustPay => !TestMode && !Unlocked && RoundsPlayed >= FreeRounds;

    public static Action<string> OnMessage;   // short text for the game to show
    public static bool Busy;                  // a purchase / restore is running

    IStoreController ctrl;
    IExtensionProvider ext;

    public static void Boot()
    {
        if (I != null) return;
        var go = new GameObject("DollStore");
        DontDestroyOnLoad(go);
        I = go.AddComponent<DollStore>();
    }

    public static void CountRound()
    {
        int n = RoundsPlayed + 1;
        PlayerPrefs.SetString("dh_day", Today);
        PlayerPrefs.SetInt("dh_rounds", n);
        try { DollKeychainSet("rounds", Today + "|" + n); } catch { }
        PlayerPrefs.Save();
    }

    void Start()
    {
        try
        {
            var b = ConfigurationBuilder.Instance(StandardPurchasingModule.Instance());
            b.AddProduct(FullId, ProductType.NonConsumable);
            UnityPurchasing.Initialize(this, b);
        }
        catch (Exception e) { Debug.LogWarning("DollStore init: " + e.Message); }
    }

    public string Price
    {
        get
        {
            if (ctrl == null) return "$8.99";
            var p = ctrl.products.WithID(FullId);
            return p != null && p.metadata != null && !string.IsNullOrEmpty(p.metadata.localizedPriceString)
                ? p.metadata.localizedPriceString : "$8.99";
        }
    }

    public void Buy()
    {
        if (ctrl == null) { Say("Store not ready. Check your internet and try again."); return; }
        Busy = true;
        ctrl.InitiatePurchase(FullId);
    }

    public void Restore()
    {
        if (ext == null) { Say("Store not ready. Check your internet and try again."); return; }
        Busy = true;
        ext.GetExtension<IAppleExtensions>().RestoreTransactions((ok, err) =>
        {
            Busy = false;
            Say(Unlocked ? "Full game restored!" : ok ? "No purchase found to restore." : "Restore failed. Try again.");
        });
    }

    static void Say(string m) { OnMessage?.Invoke(m); }

    static void SetUnlocked()
    {
        PlayerPrefs.SetInt("dh_full", 1);
        PlayerPrefs.Save();
    }

    // ---------- IAP callbacks ----------
    public void OnInitialized(IStoreController controller, IExtensionProvider extensions)
    {
        ctrl = controller;
        ext = extensions;
        var p = ctrl.products.WithID(FullId);
        if (p != null && p.hasReceipt) SetUnlocked();
    }

    public void OnInitializeFailed(InitializationFailureReason error) { Debug.LogWarning("IAP init failed: " + error); }
    public void OnInitializeFailed(InitializationFailureReason error, string message) { Debug.LogWarning("IAP init failed: " + error + " " + message); }

    public PurchaseProcessingResult ProcessPurchase(PurchaseEventArgs args)
    {
        if (args.purchasedProduct.definition.id == FullId)
        {
            SetUnlocked();
            Busy = false;
            Say("Thank you! The full game is unlocked.");
        }
        return PurchaseProcessingResult.Complete;
    }

    public void OnPurchaseFailed(Product product, PurchaseFailureReason reason)
    {
        Busy = false;
        if (reason != PurchaseFailureReason.UserCancelled) Say("Purchase failed. Try again.");
    }

    public void OnPurchaseFailed(Product product, PurchaseFailureDescription description)
    {
        Busy = false;
        if (description.reason != PurchaseFailureReason.UserCancelled) Say("Purchase failed. Try again.");
    }
}
