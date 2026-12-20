using System.Collections.Generic;
using DG.Tweening;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 설정 팝업. Canvas_Settings에 붙는다. 로비와 게임 씬이 같은 프리팹을 쓴다.
/// 창 아래의 닫기 버튼으로만 닫는다. (배경을 누르거나 Esc를 눌러도, 설정 버튼을 다시 눌러도 닫히지 않는다.)
/// 값은 PlayerPrefs에 저장하고, 바뀔 때마다 SoundChanged를 알린다. SoundManager가 BgmVolume, SfxVolume을 읽어 바로 반영한다.
/// Windows에서는 오른쪽에 화면 설정(전체 화면, 해상도, UI 크기)과 게임 종료 버튼이 붙는다. (v1.4.1)
/// 뉴비 옵션(v1.3)도 여기서 켜고 끈다. 로비에서만 바꿀 수 있고, 게임 씬에서는 보이기만 하고 잠긴다. (LobbyManager가 NewbieChanged를 받아 호스트에 알린다)
/// </summary>
public class SettingsView : UIView
{
    public override string PanelPath => "SettingsPopup/Window";
    public override string DimPath => "SettingsPopup/Dim";

    private const string BgmKey = "Settings.Bgm";
    private const string SfxKey = "Settings.Sfx";
    private const string BgmOnKey = "Settings.BgmOn";
    private const string SfxOnKey = "Settings.SfxOn";
    private const string NewbieKey = "Settings.Newbie";

    private static readonly Color SwitchOn = UIPalette.Mint;
    private static readonly Color SwitchOff = new Color32(205, 210, 224, 255);

    private const float RowStep = 112f;            // 설정 한 줄(96)과 줄 사이 간격(16). 배경음과 효과음 줄 사이 간격과 같다.
    private const float LanguageButtonWidth = 180f;
    private const float SupportButtonWidth = 220f;  // "계정 번호 복사"가 들어가게 언어 버튼보다 넓게

    /// <summary>스위치와 슬라이더 한 줄(배경음 또는 효과음).</summary>
    [System.Serializable]
    private class Channel
    {
        public Slider slider;
        public TMP_Text valueText;
        public Toggle toggle;
        public Image switchTrack;
        public RectTransform switchKnob;
        public CanvasGroup sliderGroup;
        public CanvasGroup valueGroup;
    }

    [SerializeField] private Channel bgm = new Channel();
    [SerializeField] private Channel sfx = new Channel();
    [SerializeField] private Button confirmButton; // 창 아래의 닫기 버튼 (오브젝트 이름은 ConfirmButton)

    /// <summary>소리 설정. 사운드 시스템이 읽어 가는 값이다. 꺼져 있으면 볼륨은 0으로 본다.</summary>
    public static float BgmVolume => PlayerPrefs.GetInt(BgmOnKey, 1) == 1 ? PlayerPrefs.GetFloat(BgmKey, 0.7f) : 0f;
    public static float SfxVolume => PlayerPrefs.GetInt(SfxOnKey, 1) == 1 ? PlayerPrefs.GetFloat(SfxKey, 0.7f) : 0f;

    /// <summary>볼륨이나 스위치가 바뀌면 알린다. (SoundManager가 받아서 바로 반영한다)</summary>
    public static event System.Action SoundChanged;

    /// <summary>뉴비 옵션 (v1.3). 이 기기에 저장한다. 기본은 꺼짐</summary>
    public static bool NewbieOn => PlayerPrefs.GetInt(NewbieKey, 0) == 1;

    /// <summary>뉴비 옵션이 바뀌면 알린다. (LobbyManager가 받아서 호스트에 보낸다)</summary>
    public static event System.Action NewbieChanged;

    // 에디터에서 도메인 리로드 없이 플레이를 다시 시작해도 이전 플레이의 구독이 남지 않게 한다
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        SoundChanged = null;
        NewbieChanged = null;
    }

    public override void Bind()
    {
        const string w = "SettingsPopup/Window/";
        BindChannel(bgm, w + "BgmSection/", "BgmSlider", "BgmToggle");
        BindChannel(sfx, w + "SfxSection/", "SfxSlider", "SfxToggle");
        confirmButton = Find<Button>(w + "ConfirmButton");
    }

    private void BindChannel(Channel c, string section, string sliderName, string toggleName)
    {
        c.slider = Find<Slider>(section + sliderName);
        c.valueText = Find<TMP_Text>(section + "ValueChip/ValueText");
        c.toggle = Find<Toggle>(section + toggleName);
        c.switchTrack = c.toggle != null ? c.toggle.GetComponent<Image>() : null;
        c.switchKnob = c.toggle != null ? c.toggle.transform.Find("Knob") as RectTransform : null;
        c.sliderGroup = c.slider != null ? UIFx.EnsureGroup(c.slider.gameObject) : null;
        var chip = transform.Find(section + "ValueChip");
        c.valueGroup = chip != null ? UIFx.EnsureGroup(chip.gameObject) : null;
    }

    private void Awake()
    {
        SetupChannel(bgm, BgmKey, BgmOnKey);
        SetupChannel(sfx, SfxKey, SfxOnKey);
        SetOnClick(confirmButton, Close);
        BuildLanguageSection();
        BuildNewbieSection();
        BuildSupportSection();
        BuildScreenColumn(); // 창을 넓히고 닫기 버튼을 옮기므로, 닫기 버튼을 복사하는 줄들 뒤에 만든다
        BuildRulesButton();  // 닫기 버튼의 자리가 정해진 뒤에, 그 옆에 만든다
    }

    public override void Open()
    {
        RefreshNewbieRow(); // 로비인지 게임인지는 열 때마다 본다
        SyncScreenRows();   // Alt+Enter로 바뀌었을 수 있다
        DisarmQuit();
        base.Open();
    }

    private void SetupChannel(Channel c, string volumeKey, string onKey)
    {
        if (c.slider == null || c.toggle == null) return;

        c.slider.SetValueWithoutNotify(PlayerPrefs.GetFloat(volumeKey, 0.7f));
        UpdateValueText(c);
        c.slider.onValueChanged.RemoveAllListeners();
        c.slider.onValueChanged.AddListener(v =>
        {
            PlayerPrefs.SetFloat(volumeKey, v);
            UpdateValueText(c);
            SoundChanged?.Invoke();
        });

        c.toggle.SetIsOnWithoutNotify(PlayerPrefs.GetInt(onKey, 1) == 1);
        ApplySwitch(c, c.toggle.isOn, false);
        c.toggle.onValueChanged.RemoveAllListeners();
        c.toggle.onValueChanged.AddListener(on =>
        {
            PlayerPrefs.SetInt(onKey, on ? 1 : 0);
            ApplySwitch(c, on, true);
            SoundChanged?.Invoke();
        });
    }

    private static void UpdateValueText(Channel c)
    {
        if (c.valueText != null) c.valueText.text = $"{Mathf.RoundToInt(c.slider.value * 100)}%";
    }

    /// <summary>스위치를 켜면 소리가 나고, 끄면 음소거 + 슬라이더와 값이 흐려져 못 만진다.</summary>
    private static void ApplySwitch(Channel c, bool on, bool animate)
    {
        if (c.switchTrack != null) c.switchTrack.color = on ? SwitchOn : SwitchOff;
        if (c.switchKnob != null)
        {
            float knobX = on ? 46f : 18f;
            c.switchKnob.DOKill();
            if (animate)
                c.switchKnob.DOAnchorPosX(knobX, 0.15f).SetEase(Ease.OutQuad).SetUpdate(true).SetLink(c.switchKnob.gameObject);
            else
                c.switchKnob.anchoredPosition = new Vector2(knobX, c.switchKnob.anchoredPosition.y);
        }
        foreach (var group in new[] { c.sliderGroup, c.valueGroup })
        {
            if (group == null) continue;
            group.interactable = on;
            group.alpha = on ? 1f : 0.45f;
        }
    }

    // ───────────── 언어 선택 줄 ─────────────
    // 프리팹을 고치지 않고 코드로 만든다. 효과음 줄을 복사해 같은 배경 모양을 쓰고, 그 아래에 한 줄을 더한다.

    private Button koreanButton, englishButton;

    private void BuildLanguageSection()
    {
        var window = transform.Find("SettingsPopup/Window") as RectTransform;
        var sfxSection = window != null ? window.Find("SfxSection") as RectTransform : null;
        if (window == null || sfxSection == null || confirmButton == null) return;
        if (window.Find("LanguageSection") != null) return; // 이미 만들었다

        // 효과음 줄을 복사하고 슬라이더, 스위치, 값 칸은 뺀다
        var section = Instantiate(sfxSection, window);
        section.name = "LanguageSection";
        section.anchoredPosition = sfxSection.anchoredPosition + new Vector2(0f, -RowStep);
        foreach (string child in new[] { "SfxSlider", "SfxToggle", "ValueChip" })
        {
            var t = section.Find(child);
            if (t == null) continue;
            t.gameObject.SetActive(false);
            Destroy(t.gameObject);
        }

        // 줄이 하나 늘어난 만큼 창을 키운다. (닫기 버튼은 창 아래에 붙어 있어서 같이 내려간다)
        window.sizeDelta += new Vector2(0f, RowStep);

        var labelTransform = section.Find("Label");
        if (labelTransform != null) Loc.Bind(labelTransform.GetComponent<TMP_Text>(), "언어");

        englishButton = MakeLanguageButton(section, "EnglishButton", "English", -24f);
        koreanButton = MakeLanguageButton(section, "KoreanButton", "한국어", -24f - LanguageButtonWidth - 12f);
        koreanButton.onClick.AddListener(() => ChooseLanguage(GameLanguage.Korean));
        englishButton.onClick.AddListener(() => ChooseLanguage(GameLanguage.English));
        RefreshLanguageButtons();
    }

    // 닫기 버튼을 복사해서 같은 모양의 작은 버튼을 만든다
    private Button MakeLanguageButton(RectTransform parent, string objectName, string caption, float x)
    {
        var button = Instantiate(confirmButton, parent);
        button.name = objectName;
        button.onClick.RemoveAllListeners();

        var rect = (RectTransform)button.transform;
        rect.anchorMin = rect.anchorMax = new Vector2(1f, 0.5f);
        rect.pivot = new Vector2(1f, 0.5f);
        rect.sizeDelta = new Vector2(LanguageButtonWidth, 56f);
        rect.anchoredPosition = new Vector2(x, 0f);

        var label = button.GetComponentInChildren<TMP_Text>(true);
        if (label != null) label.text = caption; // 언어 이름은 번역하지 않는다
        return button;
    }

    private void ChooseLanguage(GameLanguage language)
    {
        Loc.SetLanguage(language);
        RefreshLanguageButtons();
    }

    // 지금 쓰는 언어의 버튼을 강조한다
    private void RefreshLanguageButtons()
    {
        bool korean = Loc.Language == GameLanguage.Korean;
        Paint(koreanButton, korean);
        Paint(englishButton, !korean);
    }

    private static void Paint(Button button, bool selected)
    {
        if (button != null && button.targetGraphic != null) button.targetGraphic.color = selected ? SwitchOn : SwitchOff;
    }

    // ───────────── 뉴비 옵션 줄 (v1.3) ─────────────
    // 언어 줄처럼 프리팹을 고치지 않고 코드로 만든다. 효과음 줄을 복사해 스위치만 남기고, 언어 줄 아래에 둔다.

    private readonly Channel newbie = new Channel();
    private CanvasGroup newbieGroup;

    private void BuildNewbieSection()
    {
        var window = transform.Find("SettingsPopup/Window") as RectTransform;
        var sfxSection = window != null ? window.Find("SfxSection") as RectTransform : null;
        if (window == null || sfxSection == null) return;
        if (window.Find("NewbieSection") != null) return; // 이미 만들었다

        var section = Instantiate(sfxSection, window);
        section.name = "NewbieSection";
        section.anchoredPosition = sfxSection.anchoredPosition + new Vector2(0f, -RowStep * 2f); // 언어 줄 아래
        foreach (string child in new[] { "SfxSlider", "ValueChip" })
        {
            var t = section.Find(child);
            if (t == null) continue;
            t.gameObject.SetActive(false);
            Destroy(t.gameObject);
        }

        window.sizeDelta += new Vector2(0f, RowStep);

        var labelTransform = section.Find("Label");
        if (labelTransform != null) Loc.Bind(labelTransform.GetComponent<TMP_Text>(), "뉴비 옵션");

        var toggleTransform = section.Find("SfxToggle");
        if (toggleTransform == null) return;
        toggleTransform.name = "NewbieToggle";

        newbie.toggle = toggleTransform.GetComponent<Toggle>();
        newbie.switchTrack = newbie.toggle != null ? newbie.toggle.GetComponent<Image>() : null;
        newbie.switchKnob = toggleTransform.Find("Knob") as RectTransform;
        newbieGroup = UIFx.EnsureGroup(section.gameObject);
        if (newbie.toggle == null) return;

        newbie.toggle.onValueChanged.RemoveAllListeners();
        newbie.toggle.onValueChanged.AddListener(on =>
        {
            PlayerPrefs.SetInt(NewbieKey, on ? 1 : 0);
            ApplySwitch(newbie, on, true);
            NewbieChanged?.Invoke();
        });
        RefreshNewbieRow();
    }

    // 저장된 값을 보여 주고, 로비가 아니면(게임 중) 잠근다. 게임 중에 바꾼 값은 그 판에 반영되지 않기 때문이다
    private void RefreshNewbieRow()
    {
        if (newbie.toggle == null) return;

        newbie.toggle.SetIsOnWithoutNotify(NewbieOn);
        ApplySwitch(newbie, NewbieOn, false);

        bool canChange = FindAnyObjectByType<LobbyManager>() != null;
        newbie.toggle.interactable = canChange;
        if (newbieGroup != null) newbieGroup.alpha = canChange ? 1f : 0.45f;
    }

    // ───────────── 문의 줄 (v1.4.0) ─────────────
    // 언어 줄처럼 효과음 줄을 복사해 코드로 만들고, 뉴비 옵션 줄 아래에 둔다. 타이틀, 로비, 게임이 같은 설정창이라 어디서든 쓸 수 있다.

    private void BuildSupportSection()
    {
        var window = transform.Find("SettingsPopup/Window") as RectTransform;
        var sfxSection = window != null ? window.Find("SfxSection") as RectTransform : null;
        if (window == null || sfxSection == null || confirmButton == null) return;
        if (window.Find("SupportSection") != null) return; // 이미 만들었다

        var section = Instantiate(sfxSection, window);
        section.name = "SupportSection";
        section.anchoredPosition = sfxSection.anchoredPosition + new Vector2(0f, -RowStep * 3f); // 뉴비 옵션 줄 아래
        foreach (string child in new[] { "SfxSlider", "SfxToggle", "ValueChip" })
        {
            var t = section.Find(child);
            if (t == null) continue;
            t.gameObject.SetActive(false);
            Destroy(t.gameObject);
        }

        window.sizeDelta += new Vector2(0f, RowStep);

        var labelTransform = section.Find("Label");
        if (labelTransform != null) Loc.Bind(labelTransform.GetComponent<TMP_Text>(), "도움");

        Button contact = MakeSupportButton(section, "ContactButton", "문의하기", -24f);
        Button copyId = MakeSupportButton(section, "CopyIdButton", "계정 번호 복사", -24f - SupportButtonWidth - 12f);
        contact.onClick.AddListener(() => AppLinks.Open(AppLinks.BoardUrl));
        copyId.onClick.AddListener(() =>
        {
            string message = AppLinks.CopyAccountId();
            var toast = FindAnyObjectByType<ToastView>(FindObjectsInactive.Include); // 토스트는 씬마다 있다
            if (toast != null) toast.ShowText(message);
        });
    }

    private Button MakeSupportButton(RectTransform parent, string objectName, string caption, float x)
    {
        Button button = MakeLanguageButton(parent, objectName, caption, x);
        ((RectTransform)button.transform).sizeDelta = new Vector2(SupportButtonWidth, 56f);
        if (button.targetGraphic != null) button.targetGraphic.color = UIPalette.Neutral;

        var label = button.GetComponentInChildren<TMP_Text>(true);
        if (label != null)
        {
            label.color = UIPalette.Ink;
            label.fontSizeMax = label.fontSize; // 영어는 길어서, 칸에 안 들어가면 글자를 줄인다
            label.fontSizeMin = 14f;
            label.enableAutoSizing = true;
            Loc.Bind(label, caption);
        }
        return button;
    }

    // ───────────── 화면 설정 열과 게임 종료 (v1.4.1, Windows) ─────────────
    // 아래로 더하면 창이 화면보다 커져서, 창을 넓혀 오른쪽에 열을 하나 만든다. 웹에서는 만들지 않아 창이 그대로다.

    private const float ColumnStep = 660f;      // 한 줄의 폭(620)과 열 사이 간격(40)
    private const float StepButtonWidth = 56f;
    private const float StepValueWidth = 220f;
    private const float QuitConfirmSeconds = 3f; // 게임 중에 잘못 눌러 꺼지지 않게, 이 안에 한 번 더 눌러야 끝난다

    private Button fullscreenButton, windowedButton;
    private Button resolutionPrev, resolutionNext, scalePrev, scaleNext;
    private TMP_Text resolutionText, scaleText, quitLabel;
    private List<(int width, int height)> resolutions;
    private int resolutionIndex;
    private bool fullscreen;
    private float quitArmedUntil;

    private void BuildScreenColumn()
    {
        if (!ScreenSettings.Supported) return;

        var window = transform.Find("SettingsPopup/Window") as RectTransform;
        var bgmSection = window != null ? window.Find("BgmSection") as RectTransform : null;
        var sfxSection = window != null ? window.Find("SfxSection") as RectTransform : null;
        if (window == null || bgmSection == null || sfxSection == null || confirmButton == null) return;
        if (window.Find("ScreenSection") != null) return; // 이미 만들었다

        window.sizeDelta += new Vector2(ColumnStep, 0f);
        if (window.Find("Divider") is RectTransform divider) divider.sizeDelta += new Vector2(ColumnStep, 0f);

        Vector2 top = bgmSection.anchoredPosition + new Vector2(ColumnStep, 0f);

        RectTransform mode = MakeScreenRow(window, sfxSection, "ScreenSection", "화면", top);
        windowedButton = MakeModeButton(mode, "WindowedButton", "창 모드", -24f);
        fullscreenButton = MakeModeButton(mode, "FullscreenButton", "전체 화면", -24f - LanguageButtonWidth - 12f);
        fullscreenButton.onClick.AddListener(() => ChooseFullscreen(true));
        windowedButton.onClick.AddListener(() => ChooseFullscreen(false));

        RectTransform size = MakeScreenRow(window, sfxSection, "ResolutionSection", "해상도", top + new Vector2(0f, -RowStep));
        resolutionText = MakeStepper(size, out resolutionPrev, out resolutionNext);
        resolutionPrev.onClick.AddListener(() => StepResolution(-1));
        resolutionNext.onClick.AddListener(() => StepResolution(1));

        RectTransform scale = MakeScreenRow(window, sfxSection, "UiScaleSection", "UI 크기", top + new Vector2(0f, -RowStep * 2f));
        scaleText = MakeStepper(scale, out scalePrev, out scaleNext);
        scalePrev.onClick.AddListener(() => StepScale(-1));
        scaleNext.onClick.AddListener(() => StepScale(1));

        BuildQuitButton(window);
        SyncScreenRows();
    }

    // 효과음 줄을 복사해 배경과 이름만 남긴다
    private static RectTransform MakeScreenRow(RectTransform window, RectTransform source, string objectName, string caption, Vector2 position)
    {
        var section = Instantiate(source, window);
        section.name = objectName;
        section.anchoredPosition = position;
        foreach (string child in new[] { "SfxSlider", "SfxToggle", "ValueChip" })
        {
            var t = section.Find(child);
            if (t == null) continue;
            t.gameObject.SetActive(false);
            Destroy(t.gameObject);
        }

        var label = section.Find("Label")?.GetComponent<TMP_Text>();
        if (label != null)
        {
            label.rectTransform.sizeDelta = new Vector2(150f, label.rectTransform.sizeDelta.y);
            FitText(label);
            Loc.Bind(label, caption);
        }
        return section;
    }

    private Button MakeModeButton(RectTransform parent, string objectName, string caption, float x)
    {
        Button button = MakeLanguageButton(parent, objectName, caption, x);
        var label = button.GetComponentInChildren<TMP_Text>(true);
        if (label != null)
        {
            FitText(label);
            Loc.Bind(label, caption);
        }
        return button;
    }

    // "<  값  >" 모양. 값 글자는 줄 이름을 복사해 가운데 정렬로 둔다
    private TMP_Text MakeStepper(RectTransform section, out Button previous, out Button next)
    {
        next = MakeStepButton(section, "NextButton", ">", -24f);
        previous = MakeStepButton(section, "PreviousButton", "<", -24f - StepButtonWidth - StepValueWidth);

        var value = Instantiate(section.Find("Label").GetComponent<TMP_Text>(), section);
        value.name = "Value";
        var rect = value.rectTransform;
        rect.anchorMin = rect.anchorMax = new Vector2(1f, 0.5f);
        rect.pivot = new Vector2(1f, 0.5f);
        rect.sizeDelta = new Vector2(StepValueWidth, rect.sizeDelta.y);
        rect.anchoredPosition = new Vector2(-24f - StepButtonWidth, 0f);
        value.alignment = TextAlignmentOptions.Center;
        return value;
    }

    private Button MakeStepButton(RectTransform parent, string objectName, string caption, float x)
    {
        Button button = MakeLanguageButton(parent, objectName, caption, x);
        ((RectTransform)button.transform).sizeDelta = new Vector2(StepButtonWidth, 56f);
        if (button.targetGraphic != null) button.targetGraphic.color = UIPalette.Neutral;

        var label = button.GetComponentInChildren<TMP_Text>(true);
        if (label != null) label.color = UIPalette.Ink;
        return button;
    }

    // 영어는 길어서, 칸에 안 들어가면 글자를 줄인다
    private static void FitText(TMP_Text label)
    {
        label.fontSizeMax = label.fontSize;
        label.fontSizeMin = 14f;
        label.enableAutoSizing = true;
    }

    // 닫기 버튼은 왼쪽 열 아래로 옮기고, 같은 모양의 게임 종료 버튼을 오른쪽 열 아래에 둔다
    private void BuildQuitButton(RectTransform window)
    {
        var close = (RectTransform)confirmButton.transform;
        var button = Instantiate(confirmButton, window);
        button.name = "QuitButton";
        ((RectTransform)button.transform).anchoredPosition = close.anchoredPosition + new Vector2(ColumnStep * 0.5f, 0f);
        close.anchoredPosition += new Vector2(-ColumnStep * 0.5f, 0f);

        if (button.targetGraphic != null) button.targetGraphic.color = UIPalette.RedBg;
        quitLabel = button.GetComponentInChildren<TMP_Text>(true);
        if (quitLabel != null)
        {
            quitLabel.color = UIPalette.RedText;
            FitText(quitLabel);
            Loc.Bind(quitLabel, "게임 종료");
        }
        SetOnClick(button, PressQuit);
    }

    // ───────────── 규칙 안내 버튼 (v1.4.1 7번) ─────────────
    // 닫기 버튼을 복사해 그 옆에 둔다. 창을 키우지 않으려고 줄을 더하지 않고, 닫기 버튼 옆 자리를 쓴다.

    private void BuildRulesButton()
    {
        var window = transform.Find("SettingsPopup/Window") as RectTransform;
        if (window == null || confirmButton == null) return;
        if (window.Find("RulesButton") != null) return; // 이미 만들었다

        var close = (RectTransform)confirmButton.transform;
        var button = Instantiate(confirmButton, window);
        button.name = "RulesButton";
        var rect = (RectTransform)button.transform;

        // 닫기 버튼은 줄 폭만큼 넓어서 옆에 그냥 붙이면 겹치거나 창 밖으로 나간다. 버튼 폭을 나눠 쓴다.
        const float gap = 12f;
        float width = close.rect.width;
        var quit = window.Find("QuitButton") as RectTransform;
        if (quit != null)
        {
            // Windows: 닫기, 규칙 안내, 게임 종료 세 개를 같은 폭으로 가로로 나란히
            float left = close.anchoredPosition.x - width * 0.5f;
            float total = quit.anchoredPosition.x + width * 0.5f - left;
            float each = (total - gap * 2f) / 3f;
            PlaceButton(close, each, left + each * 0.5f);
            PlaceButton(rect, each, left + each * 1.5f + gap);
            PlaceButton(quit, each, left + each * 2.5f + gap * 2f);
        }
        else
        {
            // 웹: 닫기와 규칙 안내가 원래 닫기 버튼 자리를 반씩 나눠 쓴다
            float each = (width - gap) * 0.5f;
            float center = close.anchoredPosition.x;
            PlaceButton(close, each, center - (each + gap) * 0.5f);
            PlaceButton(rect, each, center + (each + gap) * 0.5f);
        }

        if (button.targetGraphic != null) button.targetGraphic.color = UIPalette.Neutral;
        var label = button.GetComponentInChildren<TMP_Text>(true);
        if (label != null)
        {
            label.color = UIPalette.Ink;
            FitText(label);
            Loc.Bind(label, "규칙 안내");
        }

        var shape = button.targetGraphic as Image;
        SetOnClick(button, () => RulesGuidePopup.Show(shape, label));
    }

    // 버튼의 가로 폭과 가로 위치를 정한다. (세로 위치는 그대로)
    private static void PlaceButton(RectTransform button, float width, float x)
    {
        button.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, width);
        button.anchoredPosition = new Vector2(x, button.anchoredPosition.y);
    }

    private void PressQuit()
    {
        if (Time.unscaledTime < quitArmedUntil)
        {
            ScreenSettings.Quit();
            return;
        }
        quitArmedUntil = Time.unscaledTime + QuitConfirmSeconds;
        if (quitLabel != null) Loc.Bind(quitLabel, "한 번 더 누르면 종료");
    }

    private void DisarmQuit()
    {
        quitArmedUntil = 0f;
        if (quitLabel != null) Loc.Bind(quitLabel, "게임 종료");
    }

    private void Update()
    {
        if (quitArmedUntil > 0f && Time.unscaledTime >= quitArmedUntil) DisarmQuit();
    }

    // 지금 화면 상태를 읽어 줄에 보인다. 바꾼 화면은 프레임이 끝나야 반영돼서, 바꾼 직후에는 읽지 않는다
    private void SyncScreenRows()
    {
        if (resolutionText == null) return;

        fullscreen = Screen.fullScreen;
        resolutions = ScreenRules.Resolutions(Display.main.systemWidth, Display.main.systemHeight, fullscreen);
        resolutionIndex = ScreenRules.NearestIndex(resolutions, Screen.width);
        RefreshScreenRows();
    }

    private void RefreshScreenRows()
    {
        Paint(fullscreenButton, fullscreen);
        Paint(windowedButton, !fullscreen);

        var size = resolutions[resolutionIndex];
        resolutionText.text = $"{size.width} x {size.height}";
        resolutionPrev.interactable = resolutionIndex > 0;
        resolutionNext.interactable = resolutionIndex < resolutions.Count - 1;

        int step = ScreenRules.ScaleIndex(ScreenSettings.UiScale);
        scaleText.text = $"{Mathf.RoundToInt(ScreenRules.ScaleSteps[step] * 100)}%";
        scalePrev.interactable = step > 0;
        scaleNext.interactable = step < ScreenRules.ScaleSteps.Length - 1;
    }

    // 전체 화면이나 창으로 바꿀 때는 그 방식에서 고를 수 있는 가장 큰 크기를 쓴다
    private void ChooseFullscreen(bool value)
    {
        if (value == fullscreen) return;

        fullscreen = value;
        resolutions = ScreenRules.Resolutions(Display.main.systemWidth, Display.main.systemHeight, fullscreen);
        resolutionIndex = resolutions.Count - 1;
        ApplyScreen();
    }

    private void StepResolution(int direction)
    {
        resolutionIndex = Mathf.Clamp(resolutionIndex + direction, 0, resolutions.Count - 1);
        ApplyScreen();
    }

    private void ApplyScreen()
    {
        var size = resolutions[resolutionIndex];
        ScreenSettings.SetScreen(size.width, size.height, fullscreen);
        RefreshScreenRows();
    }

    private void StepScale(int direction)
    {
        int step = Mathf.Clamp(ScreenRules.ScaleIndex(ScreenSettings.UiScale) + direction, 0, ScreenRules.ScaleSteps.Length - 1);
        ScreenSettings.SetUiScale(ScreenRules.ScaleSteps[step]);
        RefreshScreenRows();
    }
}