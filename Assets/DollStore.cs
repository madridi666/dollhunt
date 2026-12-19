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
    public static int RoundsPlayed => PlayerPrefs.GetString("dh_day", "") == Today ? PlayerPrefs.GetInt("dh_rounds", 0) : 0;
    public static bool MustPay => !Unlocked && RoundsPlayed >= FreeRounds;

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
