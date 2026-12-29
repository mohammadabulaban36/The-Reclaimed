using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using ArabicSupport;

// Scene-local presentation layer. Existing puzzle state, UI references and
// replay actions stay intact; only the two narrative screens are restyled.
public static class DungeonStoryPresentation
{
    private static readonly Color Ink = new Color(0.028f, 0.033f, 0.041f, 1f);
    private static readonly Color Gold = new Color(0.86f, 0.68f, 0.40f, 1f);
    private static readonly Color Ivory = new Color(0.96f, 0.92f, 0.83f, 1f);
    private static readonly Color Muted = new Color(0.74f, 0.72f, 0.68f, 1f);

    private static int storySceneHandle = -1;

    public static bool BlocksPause =>
        storySceneHandle >= 0 && SceneManager.GetActiveScene().handle == storySceneHandle;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void Reset() => storySceneHandle = -1;

    public static bool IsDungeon(GameObject owner) =>
        owner != null && owner.scene.name == "Dungeon_Demo";

    public static void Begin(GameObject owner)
    {
        if (IsDungeon(owner))
            storySceneHandle = owner.scene.handle;
    }

    public static void End(GameObject owner)
    {
        if (owner != null && owner.scene.handle == storySceneHandle)
            storySceneHandle = -1;
    }

    public static PlayerMovement FindPlayer(GameObject owner)
    {
        foreach (PlayerMovement player in Object.FindObjectsByType<PlayerMovement>(
                     FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            if (player.gameObject.scene == owner.scene)
                return player;
        return null;
    }

    public static void StopPlayer(PlayerMovement player)
    {
        if (player == null) return;
        player.enabled = false;
        if (player.animator == null || player.animator.runtimeAnimatorController == null) return;
        int walk = Animator.StringToHash("isWalk");
        foreach (AnimatorControllerParameter parameter in player.animator.parameters)
            if (parameter.nameHash == walk && parameter.type == AnimatorControllerParameterType.Bool)
            {
                player.animator.SetBool(walk, false);
                break;
            }
    }

    private static string Ar(string text) => ArabicFixer.Fix(text);

    private static string Lines(string first, string second) =>
        Ar(first) + "\n" + Ar(second);

    private static float Ease(float value)
    {
        float t = Mathf.Clamp01(value);
        return t * t * (3f - 2f * t);
    }

    private static CanvasGroup GetGroup(GameObject obj)
    {
        CanvasGroup group = obj.GetComponent<CanvasGroup>();
        if (group == null) group = obj.AddComponent<CanvasGroup>();
        return group;
    }

    private static CanvasGroup PreparePanel(GameObject panel)
    {
        panel.SetActive(true);
        RectTransform rect = panel.transform as RectTransform;
        if (rect != null)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
            rect.localScale = Vector3.one;
        }
        panel.transform.SetAsLastSibling();

        Image background = panel.GetComponent<Image>();
        if (background != null)
        {
            // Remove the previous giant YOU WIN sprite. The same panel now
            // becomes a clean, opaque cinematic curtain.
            background.sprite = null;
            background.type = Image.Type.Simple;
            background.color = Ink;
            background.raycastTarget = true;
        }

        CanvasGroup group = GetGroup(panel);
        group.interactable = false;
        group.blocksRaycasts = true;
        return group;
    }

    private static TextMeshProUGUI NewText(TextMeshProUGUI template, GameObject panel, string name)
    {
        Transform existing = panel.transform.Find(name);
        TextMeshProUGUI label = existing != null ? existing.GetComponent<TextMeshProUGUI>() : null;
        if (label == null)
        {
            label = Object.Instantiate(template, panel.transform, false);
            label.gameObject.name = name;
        }
        label.gameObject.SetActive(true);
        return label;
    }

    private static void Style(TextMeshProUGUI text, Color color, float size, bool bold, bool wrap)
    {
        text.color = color;
        text.fontStyle = bold ? FontStyles.Bold : FontStyles.Normal;
        text.fontSize = size;
        text.enableAutoSizing = true;
        text.fontSizeMin = size * 0.70f;
        text.fontSizeMax = size;
        text.alignment = TextAlignmentOptions.Center;
        text.textWrappingMode = wrap ? TextWrappingModes.Normal : TextWrappingModes.NoWrap;
        text.overflowMode = TextOverflowModes.Truncate;
        text.isRightToLeftText = false; // Arabic is already shaped by ArabicFixer.
        text.raycastTarget = false;
        text.margin = Vector4.zero;
        text.characterSpacing = 0f;
        text.lineSpacing = 6f;
    }

    private static void Place(RectTransform rect, float left, float bottom, float right, float top)
    {
        rect.anchorMin = new Vector2(left, bottom);
        rect.anchorMax = new Vector2(right, top);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
        rect.localScale = Vector3.one;
    }

    private static void Rule(GameObject panel)
    {
        Transform existing = panel.transform.Find("StoryRule");
        Image rule;
        if (existing == null)
        {
            GameObject obj = new GameObject("StoryRule", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            obj.transform.SetParent(panel.transform, false);
            rule = obj.GetComponent<Image>();
        }
        else rule = existing.GetComponent<Image>();

        if (rule == null) return;
        rule.color = new Color(Gold.r, Gold.g, Gold.b, 0.56f);
        rule.raycastTarget = false;
        RectTransform rect = rule.rectTransform;
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.535f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = Vector2.zero;
        rect.sizeDelta = new Vector2(120f, 2f);
    }

    private static IEnumerator FadeGroup(CanvasGroup group, float from, float to, float duration)
    {
        group.alpha = from;
        float elapsed = 0f;
        while (elapsed < duration)
        {
            elapsed += Time.unscaledDeltaTime;
            group.alpha = Mathf.Lerp(from, to, Ease(elapsed / duration));
            yield return null;
        }
        group.alpha = to;
    }

    private static IEnumerator FadeLabels(float from, float to, float duration, params TextMeshProUGUI[] labels)
    {
        float time = 0f;
        while (time < duration)
        {
            time += Time.unscaledDeltaTime;
            float alpha = Mathf.Lerp(from, to, Ease(time / duration));
            foreach (TextMeshProUGUI label in labels)
                if (label != null) label.alpha = alpha;
            yield return null;
        }
        foreach (TextMeshProUGUI label in labels)
            if (label != null) label.alpha = to;
    }

    public static IEnumerator PlayIntro(GameObject panel, TextMeshProUGUI body, float displayDuration)
    {
        CanvasGroup curtain = PreparePanel(panel);
        curtain.alpha = 1f;

        TextMeshProUGUI title = NewText(body, panel, "StoryTitle");
        TextMeshProUGUI chapter = NewText(body, panel, "StoryChapter");
        TextMeshProUGUI skip = NewText(body, panel, "StorySkip");

        Place(title.rectTransform, 0.07f, 0.62f, 0.93f, 0.80f);
        Style(title, Gold, 66f, true, false);
        title.characterSpacing = 3f;
        title.text = "THE RECLAIMED";

        Place(chapter.rectTransform, 0.11f, 0.555f, 0.89f, 0.625f);
        Style(chapter, Muted, 25f, false, false);
        chapter.text = Ar("الجزء الأول: الاستيقاظ");

        Place(body.rectTransform, 0.10f, 0.30f, 0.90f, 0.49f);
        Style(body, Ivory, 36f, false, true);
        body.text = Lines("آخر شيء أتذكره أنني ذهبت للنوم...", "لكنني استيقظت داخل زنزانة مجهولة.");

        Place(skip.rectTransform, 0.18f, 0.10f, 0.82f, 0.18f);
        Style(skip, Muted, 22f, false, false);
        skip.text = "[ SPACE ]   " + Ar("تخطي المقدمة");
        Rule(panel);

        float elapsed = 0f;
        float duration = Mathf.Max(6.8f, displayDuration + 2f);
        const float changeTime = 3.05f;
        bool second = false;

        title.alpha = chapter.alpha = body.alpha = skip.alpha = 0f;
        while (elapsed < duration)
        {
            if (Input.GetKeyDown(KeyCode.Space) || Input.GetKeyDown(KeyCode.Return))
                break;

            elapsed += Time.unscaledDeltaTime;
            title.alpha = Ease(elapsed / 0.7f);
            chapter.alpha = Ease((elapsed - 0.16f) / 0.7f);
            skip.alpha = Ease((elapsed - 0.65f) / 0.65f) *
                (0.78f + 0.22f * Mathf.Sin(elapsed * 2.2f));

            if (elapsed < changeTime)
            {
                body.alpha = Ease((elapsed - 0.25f) / 0.6f) *
                    (1f - Ease((elapsed - (changeTime - 0.35f)) / 0.35f));
            }
            else
            {
                if (!second)
                {
                    body.text = Lines("من أحضرني إلى هنا؟", "يجب أن أجد طريقا للخروج.");
                    second = true;
                }
                body.alpha = Ease((elapsed - changeTime) / 0.45f);
            }
            yield return null;
        }

        yield return FadeGroup(curtain, curtain.alpha, 0f, 0.75f);
        curtain.blocksRaycasts = false;
        panel.SetActive(false);
    }

    public static IEnumerator PlayEnding(GameObject panel, TextMeshProUGUI body, TextMeshProUGUI restartLabel)
    {
        CanvasGroup curtain = PreparePanel(panel);
        curtain.alpha = 0f;

        // A previous scene-local title may still exist; never show both titles.
        Transform oldTitle = panel.transform.Find("WinTitle");
        if (oldTitle != null) oldTitle.gameObject.SetActive(false);

        TextMeshProUGUI title = NewText(body, panel, "StoryTitle");
        TextMeshProUGUI chapter = NewText(body, panel, "StoryChapter");

        Place(title.rectTransform, 0.07f, 0.63f, 0.93f, 0.80f);
        Style(title, Gold, 60f, true, false);
        title.text = Ar("لقد نجوت");

        Place(chapter.rectTransform, 0.12f, 0.555f, 0.88f, 0.625f);
        Style(chapter, Muted, 25f, false, false);
        chapter.text = Ar("نهاية الجزء الأول");

        Place(body.rectTransform, 0.10f, 0.31f, 0.90f, 0.50f);
        Style(body, Ivory, 36f, false, true);
        body.text = Ar("أخيرا، تمكنت من الهروب...");
        Rule(panel);

        Button restart = restartLabel != null ? restartLabel.GetComponentInParent<Button>(true) : null;
        CanvasGroup buttonGroup = null;
        if (restart != null)
        {
            RectTransform rect = restart.transform as RectTransform;
            if (rect != null)
            {
                rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.19f);
                rect.pivot = new Vector2(0.5f, 0.5f);
                rect.anchoredPosition = Vector2.zero;
                rect.sizeDelta = new Vector2(310f, 64f);
                rect.localScale = Vector3.one;
            }

            restart.gameObject.SetActive(true);
            restart.interactable = false;
            buttonGroup = GetGroup(restart.gameObject);
            buttonGroup.alpha = 0f;
            buttonGroup.interactable = false;
            buttonGroup.blocksRaycasts = false;
            restartLabel.text = Ar("إعادة الجزء الأول");
            Style(restartLabel, Ink, 28f, true, false);
        }

        title.alpha = chapter.alpha = body.alpha = 1f;
        yield return FadeGroup(curtain, 0f, 1f, 0.85f);
        yield return new WaitForSecondsRealtime(1.65f);
        yield return FadeLabels(1f, 0f, 0.36f, title, chapter, body);

        title.text = "TO BE CONTINUED...";
        title.characterSpacing = 2f;
        chapter.text = Ar("يتبع في الجزء الثاني");
        body.text = Lines("لكن عندما خرجت، أدركت", "أن هذا السجن لم يكن سوى البداية.");

        yield return FadeLabels(0f, 1f, 0.75f, title, chapter, body);
        if (buttonGroup != null)
        {
            yield return FadeGroup(buttonGroup, 0f, 1f, 0.4f);
            buttonGroup.interactable = true;
            buttonGroup.blocksRaycasts = true;
            restart.interactable = true;
        }

        curtain.interactable = true;
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
    }
}
