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
        private IDisposable modalLockLease;
        private bool hasNormalizedManualLayout;
        private GameObject floatingLabelRoot;
        private Canvas floatingLabelCanvas;
        private float floatingLabelBobPhase;
        private const float FloatingLabelBaseHeight = 0.25f;

        private void OnEnable()
        {
            if (closeButton != null)
            {
                closeButton.onClick.AddListener(CloseManual);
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

            Keyboard kb = Keyboard.current;

            if (isManualOpen)
            {
                SetPromptVisible(false);
                SetFloatingLabelVisible(false);
                if (kb != null && (kb.eKey.wasPressedThisFrame || kb.escapeKey.wasPressedThisFrame))
                {
                    CloseManual();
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

            if (uiController != null)
            {
                modalLockLease = uiController.AcquireExternalModalLock("StoreCounterManual");
                uiController.AudioPlayer?.PlaySfx(StoreSfxId.PaperFlip);
            }

            if (manualPanelRoot != null)
            {
                manualPanelRoot.SetActive(true);
            }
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
                borderRt.anchoredPosition = new Vector2(0f, 12f);
                borderRt.sizeDelta = new Vector2(880f, 720f);
            }

            Transform contentTr = manualPanelRoot.transform.Find("ManualPaperBorder/ManualPaperCard/ManualContent");
            if (contentTr is RectTransform contentRt)
            {
                contentRt.sizeDelta = new Vector2(1620f, 1320f);
                contentRt.localScale = new Vector3(0.5f, 0.5f, 1f);
            }

            if (contentTr != null)
            {
                Transform titleTr = contentTr.Find("ManualTitle");
                if (titleTr != null && titleTr.TryGetComponent(out Text titleText))
                {
                    titleText.fontStyle = FontStyle.Normal;
                    titleText.fontSize = 68;
                    if (!string.IsNullOrEmpty(titleText.text) && titleText.text.Contains("설명서"))
                    {
                        titleText.text = titleText.text.Replace("설명서", "메뉴얼");
                    }
                }

                Transform bodyTr = contentTr.Find("ManualBodyText");
                if (bodyTr != null && bodyTr.TryGetComponent(out Text bodyText))
                {
                    bodyText.fontStyle = FontStyle.Normal;
                    bodyText.fontSize = 33;
                    bodyText.lineSpacing = 1.20f;
                    bodyText.verticalOverflow = VerticalWrapMode.Overflow;
                    bodyText.horizontalOverflow = HorizontalWrapMode.Wrap;
                    bodyText.rectTransform.anchoredPosition = new Vector2(0f, -138f);
                    bodyText.rectTransform.sizeDelta = new Vector2(0f, 1050f);
                    bodyText.text =
                        "1. 매장 이동 및 시점 조작\n" +
                        "   • WASD : 편의점 내부 자유 이동 (계산대 통로로 출입 가능)\n" +
                        "   • 마우스 이동 : 1인칭 시점 회전  /  E 키 : 포스기 결제 · 메뉴얼 열기/닫기\n\n" +
                        "2. 알바생 업무 지시 및 대화 기록\n" +
                        "   • R 키(누른 채 말하기) 또는 V 키 : 마이크로 알바생에게 직접 음성 지시\n" +
                        "   • Tab 키 : 보조 텍스트 명령창  /  H 키 : 하단 대화 기록 창 열기·접기\n\n" +
                        "3. 알바생 감정 · 스트레스 관리\n" +
                        "   • 스트레스 0~39 (안정) / 40~69 (불만) / 80 이상 (분노·위기 BGM)\n" +
                        "   • 스트레스 100 도달 시 알바생이 즉시 퇴사하며 게임이 종료됩니다.\n" +
                        "   • 부드러운 말투로 칭찬하거나 '잠깐 쉬어' 지시로 스트레스를 낮추세요.\n\n" +
                        "4. 영업 목표 및 시연 단축키\n" +
                        "   • 영업 시간(08:00 ~ 익일 08:00) 동안 목표 매출을 달성해 정산에 통과하세요.\n" +
                        "   • M : 매장 지도 열기·접기  /  G : 포스트잇 접기  /  F6 : 즉시 마감  /  F7 : +4시간";
                }

                Transform footerTr = contentTr.Find("ManualFooterText");
                if (footerTr != null && footerTr.TryGetComponent(out Text footerText))
                {
                    footerText.fontStyle = FontStyle.Normal;
                    footerText.fontSize = 32;
                    footerText.text = "※ 카운터 위 운영 메뉴얼 책을 화면 중앙 포인터로 조준하고 [E]를 누르면 언제든 다시 확인할 수 있습니다.";
                    footerText.rectTransform.anchoredPosition = new Vector2(0f, 14f);
                    footerText.rectTransform.sizeDelta = new Vector2(0f, 60f);
                }
            }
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
            canvasRt.sizeDelta = new Vector2(216f, 56f);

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
