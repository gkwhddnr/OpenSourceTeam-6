using System;
using OpenSourceTeam6.UI.Core;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace OpenSourceTeam6.UI.Unity
{
    using Camera = UnityEngine.Camera;
    using Time = UnityEngine.Time;
    /// <summary>
    /// 계산대 위 설명서 큐브 오브젝트와 E 키로 상호작용해 편의점 운영 설명서 패널을 여닫는 컴포넌트.
    /// </summary>
    [DefaultExecutionOrder(-20)]
    public sealed class StoreCounterManualInteractable : MonoBehaviour
    {
        [SerializeField] private StoreUiSessionController uiController;
        [SerializeField] private Camera playerCamera;
        [SerializeField] private GameObject promptRoot;
        [SerializeField] private GameObject manualPanelRoot;
        [SerializeField] private Button closeButton;
        [SerializeField] private float maxInteractDistance = 1.85f;

        private bool isManualOpen;
        private bool hasDismissedWorldLabel;
        private int lastNotifiedDayNumber;
        private int viewedDayNumber = 1;
        private IDisposable modalLockLease;
        private bool hasNormalizedManualLayout;
        private Text manualTitleText;
        private Text manualBodyText;
        private Text manualFooterText;
        private RectTransform manualScrollViewRt;
        private ScrollRect manualScrollRect;
        private RectTransform manualScrollViewportRt;
        private RectTransform manualScrollContentRt;
        private Scrollbar manualScrollbar;
        private GameObject dayNavBarRoot;
        private Button prevDayButton;
        private Button nextDayButton;
        private Text dayPageIndicatorText;
        private GameObject floatingLabelRoot;
        private Canvas floatingLabelCanvas;
        private Text floatingLabelText;
        private float floatingLabelBobPhase;
        private const float FloatingLabelBaseHeight = 0.25f;

        private readonly struct DayManualEntry
        {
            public readonly string Title;
            public readonly string Body;
            public readonly string Footer;

            public DayManualEntry(string title, string body, string footer)
            {
                Title = title;
                Body = body;
                Footer = footer;
            }
        }

        private void OnEnable()
        {
            if (closeButton != null)
            {
                closeButton.onClick.AddListener(CloseManual);
            }
            if (prevDayButton != null)
            {
                prevDayButton.onClick.RemoveListener(HandlePrevDayClicked);
                prevDayButton.onClick.AddListener(HandlePrevDayClicked);
            }
            if (nextDayButton != null)
            {
                nextDayButton.onClick.RemoveListener(HandleNextDayClicked);
                nextDayButton.onClick.AddListener(HandleNextDayClicked);
            }

            EnsureBookVisualAttached();
            if (TryGetComponent(out BoxCollider existingBox))
            {
                existingBox.center = new Vector3(0f, 0.035f, 0f);
                existingBox.size = new Vector3(0.34f, 0.085f, 0.24f);
            }
            NormalizeManualModalLayout();
            EnsureFloatingWorldLabel();
            SetPromptVisible(false);
            if (manualPanelRoot != null)
            {
                manualPanelRoot.SetActive(false);
            }
        }

        private void EnsureBookVisualAttached()
        {
            if (transform.Find("Counter_ManualBookModel") != null) return;

#if UNITY_EDITOR
            GameObject bookPrefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/ThirdParty/Shared/DanielRiches/BooksEssentials/Prefabs/BookBasicOpenWriting_1.prefab");
            if (bookPrefab == null)
            {
                bookPrefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(
                    "Assets/ThirdParty/Shared/DanielRiches/BooksEssentials/Prefabs/BookBasicOpenWriting.prefab");
            }

            if (bookPrefab == null) return;

            MeshRenderer rootRenderer = GetComponent<MeshRenderer>();
            if (rootRenderer != null) rootRenderer.enabled = false;
            Transform oldSpine = transform.Find("ManualSpineAccent");
            if (oldSpine != null) oldSpine.gameObject.SetActive(false);

            transform.position = new Vector3(-5.30f, 1.042f, -2.42f);
            transform.localScale = Vector3.one;
            transform.localEulerAngles = new Vector3(0f, -14f, 0f);

            BoxCollider boxCol = GetComponent<BoxCollider>();
            if (boxCol == null) boxCol = gameObject.AddComponent<BoxCollider>();
            boxCol.center = new Vector3(0f, 0.035f, 0f);
            boxCol.size = new Vector3(0.34f, 0.085f, 0.24f);

            GameObject bookModel = Instantiate(bookPrefab, transform);
            bookModel.name = "Counter_ManualBookModel";
            Collider[] childCols = bookModel.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < childCols.Length; i++)
            {
                if (childCols[i] != null) childCols[i].enabled = false;
            }

            MeshFilter mf = bookModel.GetComponentInChildren<MeshFilter>();
            Mesh mesh = mf != null ? mf.sharedMesh : null;
            Vector3 meshSize = mesh != null ? mesh.bounds.size : new Vector3(6.45f, 4.43f, 0.66f);
            float uniformScale = 0.34f / Mathf.Max(0.001f, meshSize.x);
            float zSign = GetOpenPagesLocalZSign(mesh);

            bookModel.transform.localPosition = Vector3.zero;
            bookModel.transform.localRotation = Quaternion.LookRotation(
                zSign >= 0f ? Vector3.up : Vector3.down,
                Vector3.forward);
            bookModel.transform.localScale = Vector3.one * uniformScale;

            ApplyRuntimeBookUrpMaterials(bookModel);

            Renderer bookRenderer = bookModel.GetComponentInChildren<Renderer>();
            if (bookRenderer != null)
            {
                float liftY = transform.position.y - bookRenderer.bounds.min.y;
                bookModel.transform.position += new Vector3(0f, liftY, 0f);
            }
#endif
        }

        private static float GetOpenPagesLocalZSign(Mesh mesh)
        {
            if (mesh == null || mesh.subMeshCount < 2) return 1f;
            Vector3[] verts = mesh.vertices;
            if (verts == null || verts.Length == 0) return 1f;

            int textSubmesh = mesh.subMeshCount >= 3 ? 2 : 1;
            int[] tris = mesh.GetTriangles(textSubmesh);
            if (tris == null || tris.Length == 0) return 1f;

            float sumZ = 0f;
            for (int i = 0; i < tris.Length; i++)
            {
                int vi = tris[i];
                if (vi >= 0 && vi < verts.Length) sumZ += verts[vi].z;
            }

            return ((sumZ / tris.Length) - mesh.bounds.center.z) >= 0f ? 1f : -1f;
        }

        private static void ApplyRuntimeBookUrpMaterials(GameObject instance)
        {
            Shader urpLit = Shader.Find("Universal Render Pipeline/Lit");
            if (urpLit == null || instance == null) return;

            Renderer[] renderers = instance.GetComponentsInChildren<Renderer>(true);
            for (int r = 0; r < renderers.Length; r++)
            {
                Material[] srcMats = renderers[r].sharedMaterials;
                if (srcMats == null) continue;
                Material[] dstMats = new Material[srcMats.Length];
                for (int m = 0; m < srcMats.Length; m++)
                {
                    Material src = srcMats[m];
                    string matName = src != null ? (src.name ?? string.Empty) : string.Empty;
                    Material mat = new Material(urpLit);
                    mat.name = "RuntimeURP_" + matName;

                    Color targetColor;
                    float smoothness;
                    if (matName.IndexOf("Text", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        matName.IndexOf("Black", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        targetColor = new Color(0.13f, 0.12f, 0.11f, 1f);
                        smoothness = 0.15f;
                    }
                    else if (matName.IndexOf("Paper", StringComparison.OrdinalIgnoreCase) >= 0 ||
                             matName.IndexOf("Page", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        targetColor = new Color(0.95f, 0.91f, 0.82f, 1f);
                        smoothness = 0.20f;
                    }
                    else if (matName.IndexOf("CoverEdge", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        targetColor = new Color(0.86f, 0.68f, 0.26f, 1f);
                        smoothness = 0.55f;
                    }
                    else
                    {
                        targetColor = new Color(0.24f, 0.15f, 0.10f, 1f);
                        smoothness = 0.35f;
                    }

                    mat.SetColor("_BaseColor", targetColor);
                    mat.SetFloat("_Smoothness", smoothness);
                    dstMats[m] = mat;
                }
                renderers[r].sharedMaterials = dstMats;
            }
        }

        private void OnDisable()
        {
            if (closeButton != null)
            {
                closeButton.onClick.RemoveListener(CloseManual);
            }
            if (prevDayButton != null)
            {
                prevDayButton.onClick.RemoveListener(HandlePrevDayClicked);
            }
            if (nextDayButton != null)
            {
                nextDayButton.onClick.RemoveListener(HandleNextDayClicked);
            }

            ForceCloseWithoutAudio();
        }

        private void Update()
        {
            if (uiController == null)
            {
                uiController = FindAnyObjectByType<StoreUiSessionController>();
                if (uiController == null) return;
            }

            if (playerCamera == null ||
                !playerCamera.isActiveAndEnabled ||
                playerCamera.gameObject.name == "LobbyOverviewCamera" ||
                playerCamera.gameObject.name == "PosSettlementCamera")
            {
                Camera mainCam = Camera.main;
                if (mainCam != null &&
                    mainCam.isActiveAndEnabled &&
                    mainCam.gameObject.name != "LobbyOverviewCamera" &&
                    mainCam.gameObject.name != "PosSettlementCamera")
                {
                    playerCamera = mainCam;
                }
            }

            // 로비로 돌아간 뒤 새 회차를 시작할 때는 설명서 안내 텍스트를 다시 표시한다.
            if (uiController.CurrentMode == UiScreenMode.Lobby)
            {
                hasDismissedWorldLabel = false;
                lastNotifiedDayNumber = 0;
            }

            // 영업 중 화면이 아니거나 화면 전환(N일차 페이드·워밍업) 중에는 상호작용 프롬프트·입력을 숨긴다.
            if (uiController.CurrentMode != UiScreenMode.InGame ||
                uiController.IsTransitionFading ||
                uiController.IsOnboardingBlocking ||
                StoreStartupLoadingWarmup.IsWarmingUp)
            {
                if (isManualOpen)
                {
                    ForceCloseWithoutAudio();
                }
                SetPromptVisible(false);
                SetFloatingLabelVisible(false);
                return;
            }

            int currentDay = DailyEventRules.ClampDay(uiController.CurrentDayNumber);
            if (currentDay != lastNotifiedDayNumber)
            {
                lastNotifiedDayNumber = currentDay;
                hasDismissedWorldLabel = false;
                viewedDayNumber = currentDay;
                UpdateFloatingLabelDayText(currentDay);
                if (isManualOpen)
                {
                    RenderManualForDay(viewedDayNumber);
                }
            }

            Keyboard kb = Keyboard.current;

            if (isManualOpen)
            {
                SetPromptVisible(false);
                SetFloatingLabelVisible(false);
                if (kb != null)
                {
                    if (kb.eKey.wasPressedThisFrame || kb.escapeKey.wasPressedThisFrame)
                    {
                        CloseManual();
                        return;
                    }

                    if (kb.leftArrowKey.wasPressedThisFrame || kb.aKey.wasPressedThisFrame)
                    {
                        StepViewedDay(-1);
                    }
                    else if (kb.rightArrowKey.wasPressedThisFrame || kb.dKey.wasPressedThisFrame)
                    {
                        StepViewedDay(1);
                    }

                    TickManualKeyboardScroll(kb);
                }
                return;
            }

            if (uiController.IsCommandOverlayOpen || uiController.IsPauseMenuOpen || uiController.IsSettingsOpen)
            {
                SetPromptVisible(false);
                SetFloatingLabelVisible(false);
                return;
            }

            // 기존 하단 화면 프롬프트 대신 설명서 위 월드 텍스트("설명서 [E]")로 안내하고, 누르면 즉시 숨긴다.
            SetPromptVisible(false);
            SetFloatingLabelVisible(!hasDismissedWorldLabel);

            bool canInteract = IsPlayerLookingAtObject();
            if (canInteract && kb != null && kb.eKey.wasPressedThisFrame)
            {
                OpenManual();
            }
        }

        private void LateUpdate()
        {
            if (floatingLabelRoot == null || floatingLabelCanvas == null || !floatingLabelCanvas.enabled) return;

            float bobY = FloatingLabelBaseHeight + Mathf.Sin(Time.time * 2.5f + floatingLabelBobPhase) * 0.018f;
            floatingLabelRoot.transform.position = transform.position + new Vector3(0f, bobY, 0f);

            Camera cam = playerCamera != null && playerCamera.isActiveAndEnabled ? playerCamera : Camera.main;
            if (cam != null)
            {
                floatingLabelRoot.transform.rotation = cam.transform.rotation;
            }
        }

        private bool IsPlayerLookingAtObject()
        {
            if (playerCamera == null) return false;

            float effectiveMaxDist = Mathf.Clamp(maxInteractDistance, 0.8f, 1.85f);
            Ray ray = playerCamera.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
            RaycastHit[] hits = Physics.RaycastAll(ray, effectiveMaxDist, ~0, QueryTriggerInteraction.Ignore);
            if (hits == null || hits.Length == 0) return false;

            Transform playerRoot = playerCamera.transform.root;
            float nearestDist = float.MaxValue;
            Transform nearestTr = null;

            for (int i = 0; i < hits.Length; i++)
            {
                Transform hitTr = hits[i].transform;
                if (hitTr == null) continue;
                if (playerRoot != null && (hitTr == playerRoot || hitTr.IsChildOf(playerRoot))) continue;

                if (hits[i].distance < nearestDist)
                {
                    nearestDist = hits[i].distance;
                    nearestTr = hitTr;
                }
            }

            return nearestTr != null && (nearestTr == transform || nearestTr.IsChildOf(transform));
        }

        public void OpenManual()
        {
            if (isManualOpen) return;
            isManualOpen = true;
            hasDismissedWorldLabel = true;
            SetPromptVisible(false);
            SetFloatingLabelVisible(false);
            NormalizeManualModalLayout();

            int currentDay = uiController != null ? DailyEventRules.ClampDay(uiController.CurrentDayNumber) : 1;
            viewedDayNumber = currentDay;
            RenderManualForDay(viewedDayNumber);

            if (uiController != null)
            {
                modalLockLease = uiController.AcquireExternalModalLock("StoreCounterManual");
                uiController.AudioPlayer?.PlaySfx(StoreSfxId.PaperFlip);
            }

            if (manualPanelRoot != null)
            {
                manualPanelRoot.SetActive(true);
            }

            RefreshManualScrollLayout(resetToTop: true);
        }

        private void NormalizeManualModalLayout()
        {
            if (hasNormalizedManualLayout || manualPanelRoot == null) return;
            hasNormalizedManualLayout = true;

            // 설명서 모달이 하단 음성 도크/우측 포스트잇 뒤로 가려지지 않도록 캔버스 정렬 순서를 상위로 올린다.
            Canvas parentCanvas = manualPanelRoot.GetComponentInParent<Canvas>();
            if (parentCanvas != null)
            {
                parentCanvas.overrideSorting = true;
                if (parentCanvas.sortingOrder < 60)
                {
                    parentCanvas.sortingOrder = 60;
                }
            }

            Transform borderTr = manualPanelRoot.transform.Find("ManualPaperBorder");
            if (borderTr is RectTransform borderRt)
            {
                borderRt.anchoredPosition = new Vector2(0f, 8f);
                borderRt.sizeDelta = new Vector2(1040f, 820f);
            }

            Transform contentTr = manualPanelRoot.transform.Find("ManualPaperBorder/ManualPaperCard/ManualContent");
            if (contentTr is RectTransform contentRt)
            {
                contentRt.sizeDelta = new Vector2(1940f, 1516f);
                contentRt.localScale = new Vector3(0.5f, 0.5f, 1f);
            }

            if (contentTr != null)
            {
                Transform titleTr = contentTr.Find("ManualTitle");
                if (titleTr != null && titleTr.TryGetComponent(out Text titleText))
                {
                    manualTitleText = titleText;
                    titleText.fontStyle = FontStyle.Normal;
                    titleText.fontSize = 70;
                    titleText.horizontalOverflow = HorizontalWrapMode.Overflow;
                    titleText.rectTransform.anchoredPosition = new Vector2(0f, -6f);
                    titleText.rectTransform.sizeDelta = new Vector2(-360f, 98f);
                }

                Transform closeBtnTr = contentTr.Find("CloseManualButton");
                if (closeBtnTr is RectTransform closeBtnRt)
                {
                    closeBtnRt.anchoredPosition = new Vector2(0f, -14f);
                    closeBtnRt.sizeDelta = new Vector2(310f, 80f);
                    Text closeLabel = closeBtnTr.GetComponentInChildren<Text>(true);
                    if (closeLabel != null)
                    {
                        closeLabel.fontSize = 40;
                    }
                }

                Transform headerRuleTr = contentTr.Find("ManualHeaderRule");
                if (headerRuleTr is RectTransform headerRuleRt)
                {
                    headerRuleRt.anchoredPosition = new Vector2(0f, -118f);
                }

                Transform bodyTr = contentTr.Find("ManualBodyText");
                if (bodyTr != null && bodyTr.TryGetComponent(out Text bodyText))
                {
                    manualBodyText = bodyText;
                    bodyText.fontStyle = FontStyle.Normal;
                    bodyText.fontSize = 46;
                    bodyText.lineSpacing = 1.28f;
                    bodyText.verticalOverflow = VerticalWrapMode.Overflow;
                    bodyText.horizontalOverflow = HorizontalWrapMode.Wrap;
                    bodyText.alignment = TextAnchor.UpperLeft;
                }

                EnsureBodyScrollView(contentTr);

                Transform footerTr = contentTr.Find("ManualFooterText");
                if (footerTr != null && footerTr.TryGetComponent(out Text footerText))
                {
                    manualFooterText = footerText;
                    footerText.fontStyle = FontStyle.Normal;
                    footerText.fontSize = 36;
                    footerText.lineSpacing = 1.18f;
                    footerText.horizontalOverflow = HorizontalWrapMode.Wrap;
                    footerText.verticalOverflow = VerticalWrapMode.Overflow;
                    footerText.rectTransform.anchoredPosition = new Vector2(0f, 12f);
                    footerText.rectTransform.sizeDelta = new Vector2(0f, 94f);
                }

                EnsureDayNavigationBar(contentTr);
                RenderManualForDay(uiController != null ? DailyEventRules.ClampDay(uiController.CurrentDayNumber) : 1);
            }
        }

        private void EnsureBodyScrollView(Transform contentTr)
        {
            if (manualScrollRect != null || contentTr == null || manualBodyText == null) return;

            GameObject scrollObj = new GameObject(
                "ManualBodyScrollView",
                typeof(RectTransform),
                typeof(Image),
                typeof(ScrollRect));
            scrollObj.transform.SetParent(contentTr, false);
            manualScrollViewRt = scrollObj.GetComponent<RectTransform>();
            manualScrollViewRt.anchorMin = Vector2.zero;
            manualScrollViewRt.anchorMax = Vector2.one;
            manualScrollViewRt.pivot = new Vector2(0.5f, 0.5f);
            manualScrollViewRt.offsetMin = new Vector2(0f, 122f);
            manualScrollViewRt.offsetMax = new Vector2(0f, -134f);

            Image scrollHitBg = scrollObj.GetComponent<Image>();
            scrollHitBg.color = new Color(0f, 0f, 0f, 0f);
            scrollHitBg.raycastTarget = true;

            GameObject viewportObj = new GameObject(
                "Viewport",
                typeof(RectTransform),
                typeof(Image),
                typeof(RectMask2D));
            viewportObj.transform.SetParent(scrollObj.transform, false);
            manualScrollViewportRt = viewportObj.GetComponent<RectTransform>();
            manualScrollViewportRt.anchorMin = Vector2.zero;
            manualScrollViewportRt.anchorMax = Vector2.one;
            manualScrollViewportRt.pivot = new Vector2(0.5f, 1f);
            manualScrollViewportRt.offsetMin = Vector2.zero;
            manualScrollViewportRt.offsetMax = new Vector2(-38f, 0f);

            Image viewportImg = viewportObj.GetComponent<Image>();
            viewportImg.color = new Color(0f, 0f, 0f, 0f);
            viewportImg.raycastTarget = true;

            GameObject scrollContentObj = new GameObject("Content", typeof(RectTransform));
            scrollContentObj.transform.SetParent(viewportObj.transform, false);
            manualScrollContentRt = scrollContentObj.GetComponent<RectTransform>();
            manualScrollContentRt.anchorMin = new Vector2(0f, 1f);
            manualScrollContentRt.anchorMax = new Vector2(1f, 1f);
            manualScrollContentRt.pivot = new Vector2(0.5f, 1f);
            manualScrollContentRt.anchoredPosition = Vector2.zero;
            manualScrollContentRt.sizeDelta = new Vector2(0f, 1200f);

            manualBodyText.transform.SetParent(manualScrollContentRt, false);
            RectTransform bodyRt = manualBodyText.rectTransform;
            bodyRt.anchorMin = new Vector2(0f, 1f);
            bodyRt.anchorMax = new Vector2(1f, 1f);
            bodyRt.pivot = new Vector2(0.5f, 1f);
            bodyRt.anchoredPosition = new Vector2(0f, -8f);
            bodyRt.sizeDelta = new Vector2(-24f, 1180f);
            bodyRt.localScale = Vector3.one;

            // 우측 세로 스크롤바
            GameObject sbObj = new GameObject("ScrollbarVertical", typeof(RectTransform), typeof(Image), typeof(Scrollbar));
            sbObj.transform.SetParent(scrollObj.transform, false);
            RectTransform sbRt = sbObj.GetComponent<RectTransform>();
            sbRt.anchorMin = new Vector2(1f, 0f);
            sbRt.anchorMax = new Vector2(1f, 1f);
            sbRt.pivot = new Vector2(1f, 0.5f);
            sbRt.anchoredPosition = new Vector2(-4f, 0f);
            sbRt.sizeDelta = new Vector2(22f, 0f);

            Image sbTrack = sbObj.GetComponent<Image>();
            sbTrack.color = new Color(0.24f, 0.20f, 0.16f, 0.16f);

            GameObject slideObj = new GameObject("SlidingArea", typeof(RectTransform));
            slideObj.transform.SetParent(sbObj.transform, false);
            RectTransform slideRt = slideObj.GetComponent<RectTransform>();
            slideRt.anchorMin = Vector2.zero;
            slideRt.anchorMax = Vector2.one;
            slideRt.offsetMin = new Vector2(2f, 4f);
            slideRt.offsetMax = new Vector2(-2f, -4f);

            GameObject handleObj = new GameObject("Handle", typeof(RectTransform), typeof(Image));
            handleObj.transform.SetParent(slideObj.transform, false);
            RectTransform handleRt = handleObj.GetComponent<RectTransform>();
            handleRt.anchorMin = Vector2.zero;
            handleRt.anchorMax = Vector2.one;
            handleRt.offsetMin = Vector2.zero;
            handleRt.offsetMax = Vector2.zero;

            Image handleImg = handleObj.GetComponent<Image>();
            handleImg.color = new Color(0.28f, 0.21f, 0.15f, 0.72f);

            manualScrollbar = sbObj.GetComponent<Scrollbar>();
            manualScrollbar.direction = Scrollbar.Direction.BottomToTop;
            manualScrollbar.handleRect = handleRt;
            manualScrollbar.targetGraphic = handleImg;
            Navigation sbNav = manualScrollbar.navigation;
            sbNav.mode = Navigation.Mode.None;
            manualScrollbar.navigation = sbNav;

            manualScrollRect = scrollObj.GetComponent<ScrollRect>();
            manualScrollRect.viewport = manualScrollViewportRt;
            manualScrollRect.content = manualScrollContentRt;
            manualScrollRect.horizontal = false;
            manualScrollRect.vertical = true;
            manualScrollRect.movementType = ScrollRect.MovementType.Clamped;
            manualScrollRect.inertia = true;
            manualScrollRect.decelerationRate = 0.135f;
            manualScrollRect.scrollSensitivity = 48f;
            manualScrollRect.verticalScrollbar = manualScrollbar;
            manualScrollRect.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.Permanent;
            manualScrollRect.verticalScrollbarSpacing = 0f;
        }

        private void TickManualKeyboardScroll(Keyboard kb)
        {
            if (manualScrollRect == null || manualScrollContentRt == null || manualScrollViewportRt == null) return;

            float overflow = manualScrollContentRt.rect.height - manualScrollViewportRt.rect.height;
            if (overflow <= 4f) return;

            float deltaPx = 0f;
            const float holdSpeedPx = 1100f;
            if (kb.downArrowKey.isPressed || kb.sKey.isPressed)
            {
                deltaPx -= holdSpeedPx * Time.unscaledDeltaTime;
            }
            if (kb.upArrowKey.isPressed || kb.wKey.isPressed)
            {
                deltaPx += holdSpeedPx * Time.unscaledDeltaTime;
            }
            if (kb.pageDownKey.wasPressedThisFrame)
            {
                deltaPx -= manualScrollViewportRt.rect.height * 0.75f;
            }
            if (kb.pageUpKey.wasPressedThisFrame)
            {
                deltaPx += manualScrollViewportRt.rect.height * 0.75f;
            }

            if (Mathf.Abs(deltaPx) > 0.01f)
            {
                float nextNorm = Mathf.Clamp01(manualScrollRect.verticalNormalizedPosition + (deltaPx / overflow));
                manualScrollRect.verticalNormalizedPosition = nextNorm;
            }
        }

        private void RefreshManualScrollLayout(bool resetToTop)
        {
            if (manualBodyText == null || manualScrollContentRt == null || manualScrollRect == null) return;

            Canvas.ForceUpdateCanvases();

            float viewportWidth = manualScrollViewportRt != null && manualScrollViewportRt.rect.width > 100f
                ? manualScrollViewportRt.rect.width
                : 1902f;
            float viewportHeight = manualScrollViewportRt != null && manualScrollViewportRt.rect.height > 100f
                ? manualScrollViewportRt.rect.height
                : 1180f;
            float textWrapWidth = Mathf.Max(400f, viewportWidth - 24f);

            TextGenerationSettings settings = manualBodyText.GetGenerationSettings(new Vector2(textWrapWidth, 0f));
            settings.scaleFactor = 1f;
            float preferredHeight = manualBodyText.cachedTextGeneratorForLayout.GetPreferredHeight(
                manualBodyText.text ?? string.Empty,
                settings);
            float bodyHeight = Mathf.Max(200f, preferredHeight + 24f);

            RectTransform bodyRt = manualBodyText.rectTransform;
            bodyRt.anchoredPosition = new Vector2(0f, -8f);
            bodyRt.sizeDelta = new Vector2(-24f, bodyHeight);

            float contentHeight = Mathf.Max(viewportHeight, bodyHeight + 36f);
            manualScrollContentRt.sizeDelta = new Vector2(0f, contentHeight);

            if (manualScrollbar != null)
            {
                bool needsScroll = contentHeight > viewportHeight + 4f;
                manualScrollbar.gameObject.SetActive(needsScroll);
            }

            if (resetToTop)
            {
                manualScrollRect.StopMovement();
                manualScrollRect.verticalNormalizedPosition = 1f;
            }
        }

        private void EnsureDayNavigationBar(Transform contentTr)
        {
            if (dayNavBarRoot != null || contentTr == null) return;

            Transform existing = contentTr.Find("ManualDayNavBar");
            if (existing != null)
            {
                dayNavBarRoot = existing.gameObject;
                return;
            }

            Font uiFont = manualBodyText != null && manualBodyText.font != null
                ? manualBodyText.font
                : ResolveManualUiFont();

            dayNavBarRoot = new GameObject("ManualDayNavBar", typeof(RectTransform));
            dayNavBarRoot.transform.SetParent(contentTr, false);
            RectTransform barRt = dayNavBarRoot.GetComponent<RectTransform>();
            barRt.anchorMin = new Vector2(0f, 0f);
            barRt.anchorMax = new Vector2(1f, 0f);
            barRt.pivot = new Vector2(0.5f, 0f);
            barRt.anchoredPosition = new Vector2(0f, 114f);
            barRt.sizeDelta = new Vector2(0f, 74f);

            prevDayButton = CreateDayNavButton(
                "PrevDayButton",
                dayNavBarRoot.transform,
                uiFont,
                "◀ 이전 일차",
                new Vector2(-320f, 0f),
                new Vector2(300f, 66f),
                HandlePrevDayClicked);

            GameObject indObj = new GameObject("DayPageIndicator", typeof(RectTransform), typeof(Text));
            indObj.transform.SetParent(dayNavBarRoot.transform, false);
            RectTransform indRt = indObj.GetComponent<RectTransform>();
            indRt.anchorMin = new Vector2(0.5f, 0.5f);
            indRt.anchorMax = new Vector2(0.5f, 0.5f);
            indRt.pivot = new Vector2(0.5f, 0.5f);
            indRt.anchoredPosition = Vector2.zero;
            indRt.sizeDelta = new Vector2(300f, 66f);

            dayPageIndicatorText = indObj.GetComponent<Text>();
            dayPageIndicatorText.font = uiFont;
            dayPageIndicatorText.fontSize = 40;
            dayPageIndicatorText.fontStyle = FontStyle.Normal;
            dayPageIndicatorText.color = new Color(0.20f, 0.14f, 0.10f, 1f);
            dayPageIndicatorText.alignment = TextAnchor.MiddleCenter;
            dayPageIndicatorText.raycastTarget = false;

            nextDayButton = CreateDayNavButton(
                "NextDayButton",
                dayNavBarRoot.transform,
                uiFont,
                "다음 일차 ▶",
                new Vector2(320f, 0f),
                new Vector2(300f, 66f),
                HandleNextDayClicked);
        }

        private static Button CreateDayNavButton(
            string name,
            Transform parent,
            Font font,
            string label,
            Vector2 anchoredPos,
            Vector2 size,
            Action onClick)
        {
            GameObject btnObj = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button));
            btnObj.transform.SetParent(parent, false);
            RectTransform rt = btnObj.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = anchoredPos;
            rt.sizeDelta = size;

            Image img = btnObj.GetComponent<Image>();
            img.color = new Color(0.24f, 0.17f, 0.12f, 0.92f);

            Button btn = btnObj.GetComponent<Button>();
            btn.targetGraphic = img;
            Navigation nav = btn.navigation;
            nav.mode = Navigation.Mode.None;
            btn.navigation = nav;
            if (onClick != null) btn.onClick.AddListener(() => onClick());

            GameObject txtObj = new GameObject("Label", typeof(RectTransform), typeof(Text));
            txtObj.transform.SetParent(btnObj.transform, false);
            RectTransform txtRt = txtObj.GetComponent<RectTransform>();
            txtRt.anchorMin = Vector2.zero;
            txtRt.anchorMax = Vector2.one;
            txtRt.offsetMin = Vector2.zero;
            txtRt.offsetMax = Vector2.zero;

            Text txt = txtObj.GetComponent<Text>();
            txt.font = font;
            txt.text = label;
            txt.fontSize = 36;
            txt.fontStyle = FontStyle.Normal;
            txt.color = new Color(0.99f, 0.96f, 0.88f, 1f);
            txt.alignment = TextAnchor.MiddleCenter;
            txt.raycastTarget = false;
            return btn;
        }

        private void HandlePrevDayClicked() => StepViewedDay(-1);
        private void HandleNextDayClicked() => StepViewedDay(1);

        private void StepViewedDay(int delta)
        {
            int maxDay = uiController != null ? DailyEventRules.ClampDay(uiController.CurrentDayNumber) : 1;
            int nextDay = Mathf.Clamp(viewedDayNumber + delta, 1, maxDay);
            if (nextDay == viewedDayNumber) return;

            viewedDayNumber = nextDay;
            RenderManualForDay(viewedDayNumber);
            uiController?.AudioPlayer?.PlaySfx(StoreSfxId.PaperFlip, 0.85f);
        }

        private void RenderManualForDay(int dayNumber)
        {
            int maxDay = uiController != null ? DailyEventRules.ClampDay(uiController.CurrentDayNumber) : 1;
            int clampedDay = Mathf.Clamp(dayNumber, 1, maxDay);
            viewedDayNumber = clampedDay;

            StoreReputationDaySnapshot repSnapshot = ResolveReputationSnapshotForManualDay(clampedDay);
            float? averageClosingStress = null;
            int recordedStressDays = 0;
            if (uiController != null &&
                uiController.TryGetAverageClosingStress(out float computedAvgStress, out int recordedDays))
            {
                averageClosingStress = computedAvgStress;
                recordedStressDays = recordedDays;
            }

            DayManualEntry entry = GetManualEntryForDay(clampedDay, repSnapshot, averageClosingStress, recordedStressDays);
            if (manualTitleText != null) manualTitleText.text = entry.Title;
            if (manualBodyText != null) manualBodyText.text = entry.Body;
            if (manualFooterText != null) manualFooterText.text = entry.Footer;

            bool showNav = maxDay > 1;
            if (manualScrollViewRt != null)
            {
                manualScrollViewRt.offsetMin = new Vector2(0f, showNav ? 204f : 122f);
                manualScrollViewRt.offsetMax = new Vector2(0f, -134f);
            }

            if (dayNavBarRoot != null)
            {
                dayNavBarRoot.SetActive(showNav);
                if (showNav)
                {
                    if (dayPageIndicatorText != null)
                    {
                        dayPageIndicatorText.text = $"{clampedDay}일차  /  {maxDay}일차";
                    }
                    if (prevDayButton != null) prevDayButton.interactable = clampedDay > 1;
                    if (nextDayButton != null) nextDayButton.interactable = clampedDay < maxDay;
                }
            }

            RefreshManualScrollLayout(resetToTop: true);
        }

        private StoreReputationDaySnapshot ResolveReputationSnapshotForManualDay(int dayNumber)
        {
            if (uiController == null)
            {
                return StoreReputationDaySnapshot.CreateDefault();
            }

            if (uiController.TryGetStoreReputationSnapshotForDay(dayNumber, out StoreReputationDaySnapshot snapshot))
            {
                return snapshot;
            }

            StoreReputationDaySnapshot latest = uiController.LatestStoreReputationSnapshot;
            if (latest.CurrentReputation > 0f || latest.HasPreviousDayEvaluation)
            {
                return new StoreReputationDaySnapshot(
                    hasPreviousDayEvaluation: false,
                    evaluatedPreviousDay: Mathf.Max(0, dayNumber - 1),
                    previousDayScore: 0f,
                    previousReviewCount: 0,
                    previousGroupReviewCount: 0,
                    previousEventPenaltyCount: 0,
                    previousEventPenaltyTotal: 0f,
                    previousMainIssue: "없음",
                    currentReputation: latest.CurrentReputation,
                    arrivalIntervalFactor: latest.ArrivalIntervalFactor);
            }

            return StoreReputationDaySnapshot.CreateDefault();
        }

        private static string BuildDailyReputationBriefing(int dayNumber, StoreReputationDaySnapshot snapshot)
        {
            int prevDay = snapshot.EvaluatedPreviousDay > 0 ? snapshot.EvaluatedPreviousDay : Mathf.Max(1, dayNumber - 1);
            string trafficSummary;
            string trafficTip;
            if (snapshot.ArrivalIntervalFactor < 1f)
            {
                trafficSummary = "증가 (80점↑ · 손님이 평소보다 더 자주 방문!)";
                trafficTip = "평판이 높아서 오늘 손님이 몰려올 거야. 매대 재고랑 계산대부터 단단히 챙겨 둬!";
            }
            else if (snapshot.ArrivalIntervalFactor > 1f)
            {
                trafficSummary = "감소 (60점↓ · 손님 방문이 뜸해짐 — 주의!)";
                trafficTip = "평판이 낮아져서 오늘 손님이 줄어들 거야. 감점 원인부터 바로 잡고 평판을 끌어올려!";
            }
            else
            {
                trafficSummary = "보통 (60~79점 · 기본 방문 속도)";
                trafficTip = "평판을 80점 이상으로 올리면 손님이 늘고, 60점 아래로 떨어지면 손님이 줄어드니 조심해.";
            }

            if (!snapshot.HasPreviousDayEvaluation)
            {
                return
                    $"[ {dayNumber}일차 매장 평가 현황 ]\n" +
                    $"   • 전날 마감 평가 기록이 없어 현재 매장 평판은 {snapshot.CurrentReputation:0.#}점 / 100점이 적용 중이야.\n" +
                    $"   • 오늘 손님 유입 : {trafficSummary}\n" +
                    $"   ※ {trafficTip}\n\n";
            }

            string yesterdayLine;
            if (snapshot.PreviousReviewCount > 0)
            {
                string groupNote = snapshot.PreviousGroupReviewCount > 0
                    ? $", 일행 {snapshot.PreviousGroupReviewCount}건 포함"
                    : string.Empty;
                yesterdayLine = $"   • 어제({prevDay}일차) 편의점 평가는 {snapshot.PreviousDayScore:0.#}점이었어. (손님 평가 {snapshot.PreviousReviewCount}건{groupNote})";
            }
            else
            {
                yesterdayLine = $"   • 어제({prevDay}일차)는 손님 평가가 적어 사건 감점만 반영됐어.";
            }

            string issueLine = !string.Equals(snapshot.PreviousMainIssue, "없음", StringComparison.Ordinal)
                ? $"   • 어제 주요 감점 요인 : {snapshot.PreviousMainIssue}" +
                  (snapshot.PreviousEventPenaltyCount > 0
                      ? $" (사건 감점 {snapshot.PreviousEventPenaltyCount}건)"
                      : string.Empty)
                : "   • 어제 주요 감점 요인 : 없음 (깔끔하게 운영했네!)";

            return
                $"[ {dayNumber}일차 매장 평가 현황 ({prevDay}일차 마감 반영) ]\n" +
                $"{yesterdayLine}\n" +
                $"{issueLine}\n" +
                $"   • 오늘 기준 매장 평판 : {snapshot.CurrentReputation:0.#}점 / 100점  →  오늘 손님 유입 : {trafficSummary}\n" +
                $"   ※ {trafficTip}\n\n";
        }

        private static DayManualEntry GetManualEntryForDay(
            int dayNumber,
            StoreReputationDaySnapshot repSnapshot,
            float? averageClosingStress = null,
            int recordedStressDays = 0)
        {
            int clampedDay = DailyEventRules.ClampDay(dayNumber);
            string repBriefing = clampedDay >= 2 ? BuildDailyReputationBriefing(clampedDay, repSnapshot) : string.Empty;

            switch (clampedDay)
            {
                case 1:
                    return new DayManualEntry(
                        "1일차 채무 상환 지침서",
                        "아이고~ 반갑네, 고갱님. 정신은 좀 들어?\n" +
                        "여기저기 끌어다 쓴 빚을 못 갚아서 결국 네 목숨을 담보로 잡힌 건 기억나겠지.\n" +
                        "그래도 내가 자비로운 사람이라 마지막 기회를 하나 줬잖아. 이 편의점을 네 앞으로 넘겨줬다고.\n" +
                        "규칙은 아주 간단해. 7일 동안 매일 마감 시점 보유 재화를 정해진 목표 재화 이상으로 넘겨.\n" +
                        "매일 마감할 때 알바 일급이 빠져나가고 남은 돈이 다음 날로 이월돼. 모자라면 마이너스(적자)로 시작하게 되니 일급 조절도 잘 계산해.\n" +
                        "하루라도 목표 재화를 못 채운다? 그날로 곧바로 강제집행 들어갈 테니까, 살아서 나가고 싶으면 눈에 불을 켜고 장사하는 게 신상에 좋을 거야.\n\n" +
                        "1. 기본 조작과 장사 흐름\n" +
                        "   • WASD / 마우스 : 매장 이동 · 시점 회전   |   E : 포스기 결제 · 손님 질문 안내 · 메뉴얼 열기/닫기\n" +
                        "   • 손님이 물건을 계산대에 올리면 포스기 앞에서 E로 직접 수금하거나, 알바생을 계산대에 세워 자동 결제하게 해.\n" +
                        "   • 소리 귀 기울이기 : 손님이 들어오면 출입문 벨소리(띠링)가 울리고, 각종 업무나 사건을 깔끔하게 처리하면 맑은 완료 알림음이 울려. 내일부터 터질 사고들도 소리로 먼저 구분할 수 있으니 사운드는 꼭 켜 두라고.\n\n" +
                        "2. 매대 채우는 법 (알바 전용 업무)\n" +
                        "   • 점장(너)은 매대를 직접 채울 수 없어! 진열은 오직 알바생에게 시켜서만 채울 수 있다.\n" +
                        "   • V : 마이크로 직접 업무 지시 (다시 V로 전송)   |   Tab : 텍스트 명령창\n" +
                        "   • \"빈 매대 채워\", \"라면 채워\", \"음료 진열해\"처럼 지시하면 알바가 해당 매대로 가서 재고를 보충해 줘. 매대 이름을 안 말하면 재고가 가장 급한 곳부터 알아서 채워 주니 수시로 시켜.\n" +
                        "   • 진열 구역 6곳 : 음료(냉장고) · 스낵 · 라면 · 생필품 · 아이스크림 · 즉석식품(FF)  (담배는 카운터 뒤 고정)\n\n" +
                        "3. 방치 · 실수 페널티 (매출 손실과 매장 평가 감점)\n" +
                        "   • 매대 품절 방치 : 손님이 찾는 매대 재고가 0개면 빈손으로 돌아가 버려. 매출을 놓칠 뿐 아니라 매장 평가까지 깎여.\n" +
                        "   • 계산 대기 이탈 : 계산대에 선 손님을 5~8초 이상 세워 두면 화를 내며 물건을 두고 나가 버려. 매출이 증발하고 매장 평가가 크게 깎여.\n" +
                        "   • 상품 위치 질문 무시 : 물건 위치를 묻는 손님에게 다가가 E로 매대를 안내하거나 알바에게 안내를 시켜. 15초 안에 답하지 않거나 틀리면 빈손으로 떠나며 평가가 깎여.\n" +
                        "   • 알바 진열 실수(파손) : 알바의 스트레스·피로도가 높을수록 진열하다 물건을 떨어뜨려 재고를 파손시킬 확률이 올라가니 컨디션을 챙겨 줘.\n\n" +
                        "4. 알바생 상태 관리 (스트레스 · 피로도 · 충성도)\n" +
                        "   • 계산대 보기, 빈 매대 채우기, 휴식까지 직접 시킬 수 있어. 네가 뽑은 녀석이니 성격에 맞춰 잘 구슬려 써먹어.\n" +
                        "   • 스트레스 : 업무·질책이 쌓이면 올라가. 높아질수록 불평·명령 거부가 늘고, 100을 찍으면 폭주해서 가게째로 끝장나니까 칭찬·휴식으로 달래 줘. 또 매일 영업 마감 시점의 스트레스가 7일 동안 평균으로 합산돼서, 7일 마감 평균 스트레스를 60 미만으로 유지해야 최고의 성공 엔딩을 볼 수 있어.\n" +
                        "   • 피로도 : 일을 계속 시키면 쌓이고, 지칠수록 딴짓·휴식·진열 실수(파손)가 잦아져. 가끔 쉬게 해 줘야 속도가 나와.\n" +
                        "   • 충성도 : 네 지시를 얼마나 잘 따를지 버텨 주는 힘이야. 높으면 힘들어도 묵묵히 일하지만, 낮거나 일급 정산 때 야박하게 굴면 툭하면 불평하고 명령을 거부해.\n\n" +
                        "5. 편의 단축키\n" +
                        "   • Q : 매장 지도   /   G : 알바 상태 메모   /   H : 대화 기록   /   Esc : 일시정지",
                        "※ 오늘 1일차는 몸풀기야. 내일부터는 매장 평가에 따라 손님 수도 달라지고 온갖 사고가 터질 테니, 매일 출근하면 이 메뉴얼부터 펼쳐 보라고. 쉽게쉽게 가자고, 고갱님.");

                case 2:
                    return new DayManualEntry(
                        "2일차 추가 지침 — 매장 평가와 바닥 청소",
                        "어이, 고갱님. 첫날은 어찌저찌 살아남았네?\n" +
                        "축하할 틈은 없어. 오늘부터는 어제 장사 평가가 손님 수에 바로 반영되고, 매장 바닥에 오물을 흘리고 다니는 손님들까지 들어오거든.\n\n" +
                        repBriefing +
                        "1. 매장 평가 시스템 (손님 수를 결정하는 핵심 규칙)\n" +
                        "   • 매일 영업이 끝나면 그날 손님들의 평가 점수가 매장 평판(0~100점)에 반영돼(기존 70% + 당일 30%). 이 평판에 따라 다음 날 들어올 손님 수가 정해지니 조심해야 해!\n" +
                        "   • 80점 이상 : 손님 유입 증가 (더 자주 방문 → 목표 재화 채우기 유리)\n" +
                        "   • 60 ~ 79점 : 손님 유입 보통 (기본 방문 속도)\n" +
                        "   • 60점 미만 : 손님 유입 감소 (손님이 뜸해져서 장사가 빡세짐!)\n" +
                        "   • 평가도가 오르는 행동(+) : 계산대 6초 이내 빠른 결제 · 품절 없이 매대 재고 유지 · 상품 위치 질문 정확한 안내 · 매장 청결 유지 (특히 2~4인 일행 손님은 평가 비중이 최대 2.5배라 더 중요해!)\n" +
                        "   • 평가도가 떨어지는 행동(-) : 계산 대기 지연 및 이탈 · 매대 품절 이탈 · 질문 무시/오답 · 바닥 오염·쓰레기·난장판·침수 방치 및 사건 실패\n\n" +
                        "2. 바닥 오염 처리 방법\n" +
                        "   • 바닥에 더러운 얼룩이 보이면 가까이 가서 E 키를 꾹 눌러. 네 손으로 직접 빗자루 들고 싹 닦아 내는 거야.\n" +
                        "   • 직접 허리 굽히기 귀찮으면 알바생한테 바닥 청소하라고 지시해. 한 번 시키면 남은 오염 구역까지 이어서 싹 치워 줘.\n" +
                        "   • 소리 구분법 : 손님이 바닥에 음료를 쏟으면 '철퍽!' 하고 액체 쏟아지는 소리가 나. 계산대에 서 있다가도 그 소리가 들리면 바로 통로부터 둘러보고, 다 닦고 나면 완료 알림음으로 깔끔히 끝났는지 확인해.\n" +
                        "   • 방치 페널티 : 오물을 오래 내버려 두면 일정 시간마다 매장 평판이 계속 깎여 나가니 보이는 족족 치워 둬.\n\n" +
                        "3. 기본 일과 유지\n" +
                        "   • 어제 하던 계산대 수금, 알바를 통한 매대 재고 채우기, 알바생 멘탈 관리는 당연히 오늘도 계속된다.\n" +
                        "   • 조작이 가물가물하면 아래 버튼이나 좌우 화살표로 1일차 쪽으로 넘겨서 다시 봐.",
                        "※ 평판이 곧 손님이고 손님이 곧 돈이야. 깨끗하게 치우고 빠르게 응대해서 오늘 목표 재화도 꼭 채우라고, 고갱님.");

                case 3:
                    return new DayManualEntry(
                        "3일차 추가 지침 — 담배 판매",
                        "벌써 3일차야, 고갱님. 생각보다 끈질기게 버티네?\n" +
                        "오늘부터는 계산대 앞으로 와서 특정 담배를 콕 집어 찾는 손님들이 끼어 들어올 거야. 단가 꽤 쏠쏠하니까 놓치지 말고 싹 다 받아먹으라고.\n\n" +
                        repBriefing +
                        "1. 담배 판매 방법\n" +
                        "   • 계산대에 선 손님이 뒤쪽을 가리키며 원하는 담배 이름을 말할 거야.\n" +
                        "   • 몸을 돌려 계산대 뒤편 담배 진열대를 보고, 손님이 말한 브랜드 담배를 E 키로 집어 와.\n" +
                        "   • 집어 든 담배를 계산대 앞 손님에게 다시 E 키로 건네주면 바로 수금 완료야.\n" +
                        "   • 소리 구분법 : 손님이 원하는 담배를 제대로 건네면 경쾌한 동전 수금음이 울리고, 엉뚱한 담배를 내밀거나 늦으면 짜증 내는 소리가 들리니 귀로도 성공 여부를 바로 알 수 있어.\n\n" +
                        "2. 실수하면 생기는 일\n" +
                        "   • 엉뚱한 담배를 내밀거나 멍하니 늑장 부리면 손님이 성질을 내며 그대로 나가 버려.\n" +
                        "   • 놓친 매출도 아깝지만 가게 평판에도 흠집이 가니까, 손님 말귀랑 진열대 위치는 제대로 봐 두라고.\n\n" +
                        "3. 어제 일과도 그대로\n" +
                        "   • 바닥에 오물 흘리고 가는 놈들도 여전히 찾아온다. 청소랑 담배 판매, 계산까지 정신 똑바로 차리고 돌려.",
                        "※ 손님이 돈 내겠다는데 담배 하나 못 찾아주면 그게 장사꾼이야? 눈썰미 좀 키워 보라고, 고갱님.");

                case 4:
                    return new DayManualEntry(
                        "4일차 추가 지침 — 취식 쓰레기와 매대 진상",
                        "슬슬 본 게임 시작이야, 고갱님. 장사가 좀 굴러간다 싶으니 이제 별의별 꼴통들이 다 꼬이기 시작하거든.\n" +
                        "오늘부터는 두 부류가 새로 들어와. 둘 다 제때 안 치우면 가게 꼴이 말이 아닐 거야.\n\n" +
                        repBriefing +
                        "1. 취식 손님과 테이블 쓰레기\n" +
                        "   • 매대에서 물건을 사서 결제한 뒤, 매장 안 테이블에 앉아 먹고 쓰레기를 그대로 버리고 가는 놈들이 생겨.\n" +
                        "   • 먹고 간 자리에 쓰레기가 쌓이면 다가가서 E 키로 치우거나 알바생에게 치우라고 시켜. 방치하면 가게 평판이 야금야금 깎여 나가.\n" +
                        "   • 소리 구분법 : 테이블 쪽에서 바스락거리는 과자 소리나 음료 마시는 소리, 트림 소리가 들리면 취식 손님이 자리에서 먹고 있다는 신호야. 곧 쓰레기가 남으니 다 먹고 일어서면 바로 치워 둬.\n\n" +
                        "2. 매대 난장판 진상 손님\n" +
                        "   • 다짜고짜 매대 물건들을 바닥에 몽땅 집어던져 쑥대밭으로 만들고 튀는 진상 놈이 나타날 거야.\n" +
                        "   • 어질러진 매대는 다시 정리해 놓기 전까지 물건이 아예 없는 취급이 돼. 그 물건을 찾는 손님들이 죄다 빈손으로 나가 버리고 평판도 크게 날아가거든.\n" +
                        "   • 난장판이 된 매대 앞에서 E 키를 꾹 누르고 있으면 바닥에 흩어진 물건들이 하나씩 제자리로 돌아가니까, 터지자마자 달려가서 수습해.\n" +
                        "   • 소리 구분법 : 진상 놈이 매대를 뒤엎는 순간 '와장창!' 하는 요란한 충돌음이 매장 전체에 울려. 다른 일을 하다가도 큰 충돌음이 들리면 즉시 매대 쪽으로 달려가 수습해.",
                        "※ 진상 놈들한테 화풀이할 시간에 매대부터 치워서 한 푼이라도 더 벌어. 네 목숨값 갚는 게 우선이잖아, 고갱님?");

                case 5:
                    return new DayManualEntry(
                        "5일차 추가 지침 — 폭우와 매장 침수",
                        "하늘도 참 고갱님 편은 아닌가 봐. 오늘부터는 갑자기 억수같은 폭우가 쏟아지면서 매장 바닥으로 물이 차오를 거거든.\n" +
                        "이 싸구려 건물 배수가 영 시원찮아서, 가만히 놔두면 가게가 그대로 물바다가 돼 버려.\n\n" +
                        repBriefing +
                        "1. 침수 대처 방법\n" +
                        "   • 비가 거세지고 바닥에 물이 차오르기 시작하면 출입구 근처 바닥에 있는 배수구 뚜껑으로 달려가.\n" +
                        "   • 배수구 앞에서 E 키를 꾹 눌러 뚜껑을 열어 젖혀야 고인 물이 쑥 빠져나가.\n" +
                        "   • 바쁘면 알바생한테 배수구 좀 열라고 시켜도 돼. 누가 열든 물만 제때 빼면 장땡이야.\n" +
                        "   • 소리 구분법 : 폭우가 시작되면 굵은 빗소리가 서서히 커지며 침수를 예고해. 배수구를 열어 물이 빠지는 동안엔 시원하게 물 내려가는 소리가 울리고, 바닥 물이 완전히 빠지면 완료 알림음이 나니까 소리로 배수 완료를 확인해.\n\n" +
                        "2. 방치하면 생기는 일\n" +
                        "   • 바닥에 물이 찰랑거리는데 제정신으로 쇼핑할 손님이 있겠어?\n" +
                        "   • 침수가 심해질수록 손님들이 전부 쫓겨나고 평판이 곤두박질칠 테니, 비 소리 들리면 출입구 바닥부터 살피라고.\n\n" +
                        "3. 누적 사건 주의\n" +
                        "   • 바닥 오염, 담배 주문, 취식 쓰레기, 매대 진상까지 전부 동시에 터질 수 있어. 이제 슬슬 숨 쉴 틈 없을 거야.",
                        "※ 물에 빠져 죽기 전에 빚 못 갚아서 나한테 먼저 잡혀갈 수도 있어. 배수구 뚜껑 잘 챙기라고, 고갱님.");

                case 6:
                    return new DayManualEntry(
                        "6일차 추가 지침 — 도둑과 방화범",
                        "아이고~ 여기까지 버틴 건 인정해 주지, 고갱님. 근데 오늘 들어오는 놈들은 단순 진상이 아니라 진짜 범죄자 놈들이야.\n" +
                        "정신 줄 놓는 순간 가게고 목숨이고 한 방에 날아가니까 똑바로 읽어 둬.\n\n" +
                        repBriefing +
                        "1. 도둑 손님 검거\n" +
                        "   • 매대에서 물건을 슬쩍 훔쳐서 계산도 안 하고 출입문으로 내빼려는 도둑놈이 들어와.\n" +
                        "   • 가게 밖으로 튀기 전에 직접 쫓아가서 E 키로 붙잡거나, 알바생한테 도둑 잡으라고 소리쳐. 놓치면 물건값에 평판까지 왕창 뜯긴다.\n" +
                        "   • 소리 구분법 : 도둑놈은 처음 들어올 땐 발소리도 안 내고 슬쩍 숨어들어와. 그러다 물건을 훔쳐서 도망치기 시작하는 순간, 바닥을 다급하게 뛰어가는 빠른 발소리가 크게 들리니까 뛰는 발소리가 나면 바로 쫓아가서 잡아!\n\n" +
                        "2. 방화범 침입과 112 신고\n" +
                        "   • 더 골치 아픈 놈이야. 휘발유통을 들고 들어와 매장 바닥에 기름을 들이붓기 시작하는 미친 놈이 나타날 거야.\n" +
                        "   • 놈이 불을 지르기 전에 계산대 오른쪽 테이블 위에 놓인 스마트폰에 E 키를 눌러 키패드로 112를 입력해. 알바생한테 경찰에 신고하라고 지시해도 돼.\n" +
                        "   • 제때 신고만 넣으면 경찰이 들이닥쳐 수갑 채워 끌고 가지만... 한 발 늦으면 편의점이 통째로 잿더미가 되고, 네 장사도 거기서 끝장이야.\n" +
                        "   • 소리 구분법 : 방화범이 침입하면 멀리서 사이렌 소리가 울리기 시작하고, 바닥에 기름을 붓는 동안엔 '쏴아' 물 붓는 소리와 '찰칵' 라이터 켜는 소리가 번갈아 들려. 이 소리가 들리면 두말 말고 우측 테이블 스마트폰으로 112부터 눌러! 신고에 성공하면 사이렌이 가까워지며 경찰이 뛰어 들어올 거야.",
                        "※ 내 돈 나올 가게를 불태우게 놔두면 내가 가만둘 것 같아? 기름 냄새 나면 무조건 112부터 눌러, 고갱님.");

                default:
                    string day7StressStatusLine = averageClosingStress.HasValue && recordedStressDays > 0
                        ? $"   • 현재까지 마감 평균 스트레스 ({recordedStressDays}일 기준) : {averageClosingStress.Value:0.#} / 100  (목표: 7일 마감 평균 60 미만)\n"
                        : string.Empty;
                    return new DayManualEntry(
                        "7일차 최후 지침 — 본사 감사관과 마지막 상환",
                        "드디어 마지막 7일차야, 고갱님. 솔직히 여기까지 살아남을 줄은 몰랐는데 제법 독하네?\n" +
                        "오늘 하루만 버텨서 마지막 목표 재화를 채워 오면, 지긋지긋한 원금에 이자까지 여기서 깔끔하게 탕감해 주지.\n\n" +
                        repBriefing +
                        "1. 본사 감사관의 감시\n" +
                        "   • 대신 마지막 날이라고 곱게 보내 줄 리 없잖아? 오늘 매장에 본사 감사관이 직접 나와서 네 일거수일투족을 감시할 거야.\n" +
                        "   • 감사관이 눈을 부릅뜨고 있는 동안에는 지금까지 겪었던 모든 사건이 평소보다 훨씬 촉박한 시간 안에 터지고, 실수했을 때 돌아오는 평가 타격도 1.5배로 무거워져.\n\n" +
                        "2. 마지막 날을 넘기는 법\n" +
                        "   • 청소, 담배, 쓰레기, 매대 진상, 침수 배수구, 도둑, 방화범까지 어느 하나 놓치지 말고 총력전으로 막아 내.\n" +
                        "   • 소리 단서 총동원 : 눈만으로 매장 전체를 다 살피기엔 정신없을 거야. 음료 쏟아지는 소리, 매대 충돌음, 빗소리·배수 소리, 도둑이 훔치고 뛰는 발소리, 방화범의 사이렌·기름 붓는 소리·라이터 소리까지 귀로 먼저 구분해서 급한 불부터 끄라고.\n" +
                        "   • 그리고 마지막까지 네 옆에서 뛰는 알바생 멘탈도 잘 붙들어 둬. 다 이겨 놓고 마지막 날에 녀석이 꼭지 돌아 버리면 억울해서 눈도 못 감을 테니까.\n\n" +
                        "3. 최후의 결산\n" +
                        "   • 7일차 목표 재화를 채워 영업이 무사히 끝나면 드디어 결판이 난다. 1~7일차 마감 시점 알바 스트레스 평균이 60 미만(감정 거부 3회 미만)이면 최고의 성공 엔딩, 60 이상이면 찝찝한 고스트레스 성공 엔딩으로 갈려.\n" +
                        day7StressStatusLine +
                        "   • 멋지게 빚 청산하고 인생 역전할지, 여기서 끝장날지는 네 손에 달렸어.",
                        "※ 자, 마지막 수금 날이야. 멋지게 해내면 나도 박수 쳐 줄게. 쉽게쉽게 끝내 보자고, 고갱님!");
            }
        }

        private void UpdateFloatingLabelDayText(int dayNumber)
        {
            if (floatingLabelText == null) return;
            int d = DailyEventRules.ClampDay(dayNumber);
            floatingLabelText.text = d <= 1 ? "메뉴얼 [E]" : $"{d}일차 메뉴얼 [E]";
        }

        public void CloseManual()
        {
            if (!isManualOpen) return;
            isManualOpen = false;

            if (manualPanelRoot != null)
            {
                manualPanelRoot.SetActive(false);
            }

            modalLockLease?.Dispose();
            modalLockLease = null;

            uiController?.AudioPlayer?.PlaySfx(StoreSfxId.PaperFlip);
        }

        private void ForceCloseWithoutAudio()
        {
            isManualOpen = false;
            SetPromptVisible(false);
            if (manualPanelRoot != null)
            {
                manualPanelRoot.SetActive(false);
            }

            modalLockLease?.Dispose();
            modalLockLease = null;
        }

        private void SetPromptVisible(bool visible)
        {
            if (promptRoot != null && promptRoot.activeSelf != visible)
            {
                promptRoot.SetActive(visible);
            }
        }

        private void EnsureFloatingWorldLabel()
        {
            if (floatingLabelRoot != null) return;

            Transform existing = transform.Find("ManualFloatingLabel");
            if (existing != null)
            {
                floatingLabelRoot = existing.gameObject;
                floatingLabelCanvas = existing.GetComponent<Canvas>();
                floatingLabelText = existing.GetComponentInChildren<Text>(true);
                return;
            }

            GameObject labelObj = new GameObject("ManualFloatingLabel", typeof(RectTransform));
            labelObj.transform.SetParent(transform, false);
            labelObj.transform.position = transform.position + new Vector3(0f, FloatingLabelBaseHeight, 0f);
            labelObj.transform.localScale = Vector3.one * 0.00175f;

            Canvas canvas = labelObj.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.sortingOrder = 45;

            RectTransform canvasRt = labelObj.GetComponent<RectTransform>();
            canvasRt.sizeDelta = new Vector2(268f, 56f);

            GameObject bgObj = new GameObject("BadgeBg", typeof(RectTransform), typeof(Image), typeof(Outline));
            bgObj.transform.SetParent(labelObj.transform, false);
            RectTransform bgRt = bgObj.GetComponent<RectTransform>();
            bgRt.anchorMin = Vector2.zero;
            bgRt.anchorMax = Vector2.one;
            bgRt.offsetMin = Vector2.zero;
            bgRt.offsetMax = Vector2.zero;

            Image bgImg = bgObj.GetComponent<Image>();
            bgImg.color = new Color(0.11f, 0.14f, 0.21f, 0.92f);
            bgImg.raycastTarget = false;

            Outline border = bgObj.GetComponent<Outline>();
            border.effectColor = new Color(0.96f, 0.78f, 0.30f, 0.92f);
            border.effectDistance = new Vector2(2f, -2f);

            GameObject txtObj = new GameObject("LabelText", typeof(RectTransform), typeof(Text));
            txtObj.transform.SetParent(bgObj.transform, false);
            RectTransform txtRt = txtObj.GetComponent<RectTransform>();
            txtRt.anchorMin = Vector2.zero;
            txtRt.anchorMax = Vector2.one;
            txtRt.offsetMin = new Vector2(10f, 4f);
            txtRt.offsetMax = new Vector2(-10f, -4f);

            Font uiFont = ResolveManualUiFont();
            Text txt = txtObj.GetComponent<Text>();
            txt.font = uiFont;
            txt.fontSize = 28;
            txt.fontStyle = FontStyle.Normal;
            txt.alignment = TextAnchor.MiddleCenter;
            txt.color = new Color(1f, 0.96f, 0.86f, 1f);
            txt.horizontalOverflow = HorizontalWrapMode.Overflow;
            txt.verticalOverflow = VerticalWrapMode.Overflow;
            txt.raycastTarget = false;
            txt.text = "메뉴얼 [E]";
            floatingLabelText = txt;

            UiCrispTypographyUtility.ApplyToHierarchy(labelObj);

            // 기존 씬 포스트잇 안내 문구에 '설명서'가 남아있으면 런타임에서도 '메뉴얼'로 통일한다.
            Text[] sceneTexts = FindObjectsByType<Text>(FindObjectsInactive.Include);
            for (int i = 0; i < sceneTexts.Length; i++)
            {
                Text st = sceneTexts[i];
                if (st != null && !string.IsNullOrEmpty(st.text) && st.text.Contains("포스기 결제 / 설명서"))
                {
                    st.text = st.text.Replace("포스기 결제 / 설명서", "포스기 결제 / 메뉴얼");
                }
            }

            floatingLabelRoot = labelObj;
            floatingLabelCanvas = canvas;
            floatingLabelBobPhase = UnityEngine.Random.Range(0f, Mathf.PI * 2f);
            SetFloatingLabelVisible(false);
        }

        private Font ResolveManualUiFont()
        {
            Text[] allTexts = FindObjectsByType<Text>(FindObjectsInactive.Include);
            Font fallback = null;
            for (int i = 0; i < allTexts.Length; i++)
            {
                Font f = allTexts[i] != null ? allTexts[i].font : null;
                if (f == null) continue;
                string fn = f.name ?? string.Empty;
                bool isHandwriting =
                    fn.IndexOf("Kyobo", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    fn.IndexOf("Hand", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    fn.IndexOf("Paper", StringComparison.OrdinalIgnoreCase) >= 0;
                if (!isHandwriting)
                {
                    if (fn.IndexOf("Busan", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        fn.IndexOf("Noto", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        fn.IndexOf("Pretendard", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        fn.IndexOf("Nanum", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        fn.IndexOf("Malgun", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        return f;
                    }
                    if (fallback == null) fallback = f;
                }
            }

            if (fallback != null) return fallback;

            Font loaded = Resources.Load<Font>("Fonts/NotoSansKR-Regular");
            if (loaded != null) return loaded;

            return Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        }

        private void SetFloatingLabelVisible(bool visible)
        {
            if (floatingLabelCanvas != null && floatingLabelCanvas.enabled != visible)
            {
                floatingLabelCanvas.enabled = visible;
            }
            if (floatingLabelRoot != null && floatingLabelRoot.activeSelf != visible)
            {
                floatingLabelRoot.SetActive(visible);
            }
        }
    }
}
