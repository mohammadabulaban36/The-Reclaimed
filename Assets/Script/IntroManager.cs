using System.Collections;
﻿using UnityEngine;
using TMPro;
using ArabicSupport;

public class IntroManager : MonoBehaviour
{
    [Header("إعدادات لوحة البداية")]
    public GameObject introPanel; // اللوحة (Panel)
    public TextMeshProUGUI introText; // النص داخل اللوحة
    public float displayDuration = 2f; // مدة ظهور الرسالة بالثواني (يمكنك تعديلها)

    void Start()
    {
        if (DungeonStoryPresentation.IsDungeon(gameObject) && introPanel != null && introText != null)
        {
            StartCoroutine(PlayDungeonIntro());
            return;
        }

        // 1. إظهار اللوحة
        if (introPanel != null) introPanel.SetActive(true);

        // 2. كتابة النص وتصحيحه
        if (introText != null)
        {
            string message = "ماذا حدث لي؟ لقد كنت نائماً...\nإذا نجوت، سوف أستعيد جسدي!";
            introText.text = ArabicFixer.Fix(message);
        }

        // 3. إخفاء الماوس وقفل حركة اللاعب والكاميرا مؤقتاً
        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;

        // تعطيل سكربت حركة اللاعب والكاميرا إن وجدوا
        TogglePlayerControls(false);

        // 4. استخدام Coroutine بدل Invoke لأن Invoke لا يعمل إذا توقف الزمن (ولكن هنا الزمن شغال طبيعي)
        Invoke("HideIntro", displayDuration);
    }

    private IEnumerator PlayDungeonIntro()
    {
        DungeonStoryPresentation.Begin(gameObject);
        PlayerMovement movement = DungeonStoryPresentation.FindPlayer(gameObject);
        bool wasEnabled = movement != null && movement.enabled;
        DungeonStoryPresentation.StopPlayer(movement);
        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;

        // Keep the camera alive so the scene is already framed when the
        // cinematic curtain fades away. The story lock prevents orbit input.
        yield return DungeonStoryPresentation.PlayIntro(introPanel, introText, displayDuration);

        if (movement != null) movement.enabled = wasEnabled;
        DungeonStoryPresentation.End(gameObject);
        // A skip press must not also jump or interact in this same frame.
        yield return null;
        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;
    }

    void HideIntro()
    {
        // 5. إخفاء اللوحة وإعادة التحكم للاعب
        if (introPanel != null) introPanel.SetActive(false);
        TogglePlayerControls(true);
    }

    void TogglePlayerControls(bool enable)
    {
        // تعطيل أو تفعيل حركة الكاميرا واللاعب مؤقتاً
        MouseCamLook camLook = FindObjectOfType<MouseCamLook>();
        if (camLook != null) camLook.enabled = enable;

        PlayerMovement movement = FindObjectOfType<PlayerMovement>();
        if (movement != null) movement.enabled = enable;
    }
}