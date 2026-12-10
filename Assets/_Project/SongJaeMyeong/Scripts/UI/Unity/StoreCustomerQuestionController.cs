using System;
using System.Collections.Generic;
using OpenSourceTeam6.Customers.Unity;
using OpenSourceTeam6.UI.Core;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace OpenSourceTeam6.UI.Unity
{
    using Camera = UnityEngine.Camera;
    using Time = UnityEngine.Time;

    /// <summary>
    /// 입장 후 상품 위치를 물어보는 손님(AskForLocation / AskWhenMissing)을 처리하는 컨트롤러.
    /// - 손님 머리 위에 실제 한글 상품명 말풍선("[상품명] 어디에 있나요?") 표시 및 채팅 로그 안내
    /// - 매대 번호(1~7번)는 매장 지도(Q)에서만 확인 가능
    /// - 플레이어가 질문 중인 손님을 바라보고 [E] 키로 상호작용하면 "몇 번 매대인지" 선택지 모달 표시
    ///   (정답 선택 시 물건 집고 계산, 오답 선택 시 빈손 퇴장)
    /// - 알바생은 자동 답변하지 않고, 플레이어가 AI 알바에게 음성/텍스트("손님 안내해줘" 등)로
    ///   지시했을 때만 이동·지목 모션(Point)과 함께 매대 위치를 안내한다.
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(-20)]
    public sealed class StoreCustomerQuestionController : MonoBehaviour
    {
        public readonly struct ShelfChoiceDefinition
        {
            public readonly int ShelfNumber;
            public readonly ProductCategory ProductCategory;
            public readonly StoreItemCategory StoreCategory;
            public readonly string ShortZoneName;

            public ShelfChoiceDefinition(
                int shelfNumber,
                ProductCategory productCategory,
                StoreItemCategory storeCategory,
                string shortZoneName)
            {
                ShelfNumber = shelfNumber;
                ProductCategory = productCategory;
                StoreCategory = storeCategory;
                ShortZoneName = shortZoneName;
            }
        }

        public static readonly ShelfChoiceDefinition[] ShelfDefinitions =
        {
            new ShelfChoiceDefinition(1, ProductCategory.Drink, StoreItemCategory.Drink, "워크인 냉장고"),
            new ShelfChoiceDefinition(2, ProductCategory.Snack, StoreItemCategory.Snack, "스낵 매대"),
            new ShelfChoiceDefinition(3, ProductCategory.Ramen, StoreItemCategory.Ramen, "라면 매대"),
            new ShelfChoiceDefinition(4, ProductCategory.Daily, StoreItemCategory.Daily, "생필품 매대"),
            new ShelfChoiceDefinition(5, ProductCategory.IceCream, StoreItemCategory.IceCream, "아이스크림 냉동고"),
            new ShelfChoiceDefinition(6, ProductCategory.FreshFood, StoreItemCategory.FreshFood, "FF·즉석식품"),
            new ShelfChoiceDefinition(7, ProductCategory.Cigarette, StoreItemCategory.Cigarette, "카운터 담배")
        };

        private sealed class ActiveQuestionEntry
        {
            public int CustomerId;
            public ProductCategory Category;
            public StoreItemCategory StoreCategory;
            public int CorrectShelfNumber;
            public string RawProductName;
            public string KoreanItemName;
            public Transform CustomerTransform;
            public Transform Respondent;
            public bool AsksPlayer;
            public GameObject SpeechBubbleObj;
            public Text BubbleLine1;
            public Text BubbleLine2;
        }

        [SerializeField] private NpcPopulationController population;
        [SerializeField] private InGameHudPresenter hud;
        [SerializeField] private StoreUiSessionController session;
        [SerializeField] private Transform playerTarget;
        [SerializeField] private NpcEmployeeAnimation employee;

        private StoreInventoryManager inventoryManager;
        private bool subscribed;
        private readonly List<ActiveQuestionEntry> activeQuestions = new List<ActiveQuestionEntry>(4);

        // Shelf choice modal UI
        private GameObject modalCanvasObj;
        private GameObject modalRootObj;
        private Text modalQuestionText;
        private Text modalSubHintText;
        private int activeModalCustomerId = -1;
        private IDisposable modalLockLease;

        private static Dictionary<StoreItemCategory, List<string>> cachedCategoryItemNames;

        public bool IsChoiceModalOpen => activeModalCustomerId >= 0 && modalRootObj != null && modalRootObj.activeSelf;

        public bool HasPendingQuestion
        {
            get
            {
                if (population == null) return false;
                for (int i = 0; i < activeQuestions.Count; i++)
                {
                    if (population.IsProductQuestionPending(activeQuestions[i].CustomerId))
                    {
                        return true;
                    }
                }
                return false;
            }
        }

        public int ActiveQuestionCount
        {
            get
            {
                if (population == null) return 0;
                int count = 0;
                for (int i = 0; i < activeQuestions.Count; i++)
                {
                    if (population.IsProductQuestionPending(activeQuestions[i].CustomerId))
                    {
                        count++;
                    }
                }
                return count;
            }
        }

        public void Initialize(
            StoreInventoryManager inventory,
            StoreUiSessionController uiSession,
            NpcPopulationController npcPop,
            InGameHudPresenter inGameHud)
        {
            if (inventory != null) inventoryManager = inventory;
            if (uiSession != null) session = uiSession;
            if (npcPop != null && population != npcPop)
            {
                UnsubscribePopulation();
                population = npcPop;
            }
            if (inGameHud != null) hud = inGameHud;

            ResolveRuntimeDependencies();
            SubscribePopulation();
        }

        private void OnEnable()
        {
            ResolveRuntimeDependencies();
            SubscribePopulation();
        }

        private void Start()
        {
            ResolveRuntimeDependencies();
            SubscribePopulation();
        }

        private void OnDisable()
        {
            UnsubscribePopulation();
            CloseChoiceModal(unpauseTimeout: true);
            ClearAllActiveQuestions();
        }

        private void OnDestroy()
        {
            UnsubscribePopulation();
            CloseChoiceModal(unpauseTimeout: true);
            ClearAllActiveQuestions();
            if (modalCanvasObj != null)
            {
                Destroy(modalCanvasObj);
                modalCanvasObj = null;
                modalRootObj = null;
            }
        }

        private void ResolveRuntimeDependencies()
        {
            if (session == null) session = FindAnyObjectByType<StoreUiSessionController>();
            if (population == null) population = FindAnyObjectByType<NpcPopulationController>();
            if (inventoryManager == null) inventoryManager = FindAnyObjectByType<StoreInventoryManager>();
            if (hud == null) hud = FindAnyObjectByType<InGameHudPresenter>();
            if (employee == null) employee = FindAnyObjectByType<NpcEmployeeAnimation>();

            if (playerTarget == null)
            {
                if (population != null && population.PlayerQuestionTarget != null)
                {
                    playerTarget = population.PlayerQuestionTarget;
                }
                else
                {
                    GameObject rig = GameObject.Find("PlayerRig");
                    if (rig != null)
                    {
                        playerTarget = rig.transform;
                    }
                    else if (Camera.main != null)
                    {
                        playerTarget = Camera.main.transform.root;
                    }
                }
            }

            if (population != null)
            {
                Transform desiredEmp = employee != null ? employee.transform : population.EmployeeQuestionTarget;
                if (population.PlayerQuestionTarget == null || population.EmployeeQuestionTarget == null)
                {
                    population.SetQuestionTargets(playerTarget, desiredEmp);
                }
                // 플레이어가 직접 [E]로 응답하거나 AI 알바에게 음성 지시할 여유 시간 확보
                population.SetQuestionTimeout(28f);
            }
        }

        private void SubscribePopulation()
        {
            if (subscribed || population == null) return;
            population.CustomerAskedForProduct += OnCustomerAsked;
            subscribed = true;
        }

        private void UnsubscribePopulation()
        {
            if (!subscribed || population == null) return;
            population.CustomerAskedForProduct -= OnCustomerAsked;
            subscribed = false;
        }

        private void OnCustomerAsked(int customerId, string productName, Transform respondent)
        {
            ResolveRuntimeDependencies();
            RemoveQuestionEntryByCustomerId(customerId);

            ProductCategory prodCat = ProductCategory.Drink;
            Transform customerTr = null;
            Transform actualRespondent = respondent;
            string rawName = productName ?? string.Empty;

            if (population != null &&
                population.TryGetPendingQuestionDetails(
                    customerId,
                    out ProductCategory foundCat,
                    out string foundName,
                    out Transform foundCustomerTr,
                    out Transform foundRespondent,
                    out _,
                    out _))
            {
                prodCat = foundCat;
                if (!string.IsNullOrWhiteSpace(foundName)) rawName = foundName;
                customerTr = foundCustomerTr;
                if (foundRespondent != null) actualRespondent = foundRespondent;
            }
            else
            {
                prodCat = InferProductCategoryFromName(rawName);
            }

            StoreItemCategory storeCat = ToStoreItemCategory(prodCat);
            int correctShelfNumber = GetShelfNumberForCategory(storeCat);
            string koreanItemName = ResolveKoreanItemDisplayName(storeCat, rawName, customerId);
            bool asksPlayer = IsPlayerRespondent(actualRespondent);

            ActiveQuestionEntry entry = new ActiveQuestionEntry
            {
                CustomerId = customerId,
                Category = prodCat,
                StoreCategory = storeCat,
                CorrectShelfNumber = correctShelfNumber,
                RawProductName = rawName,
                KoreanItemName = koreanItemName,
                CustomerTransform = customerTr,
                Respondent = actualRespondent,
                AsksPlayer = asksPlayer
            };

            if (customerTr != null)
            {
                AttachQuestionSpeechBubble(entry);
            }

            activeQuestions.Add(entry);

            string who = asksPlayer ? "사장님" : "직원분";
            if (hud != null)
            {
                hud.AppendChatLog($"손님 {customerId}", $"{who}, {koreanItemName} 어디에 있나요?", ChatLogSenderKind.Customer);
            }

            if (session != null)
            {
                session.AudioPlayer?.PlaySfx(StoreSfxId.UiClick, 0.85f);
                session.PushCommandFeedback(
                    new VoiceCommandFeedback(
                        CommandFeedbackKind.Info,
                        string.Empty,
                        "CUSTOMER_QUESTION",
                        $"[손님 문의] 손님 {customerId}: \"{koreanItemName} 어디에 있나요?\" → [E] 매대 선택 또는 알바에게 '손님 안내해' 지시!"),
                    playFeedbackSfx: false);
            }
        }

        private void Update()
        {
            if (population == null) return;

            bool isPlayableInGame = session == null ||
                                    (session.CurrentMode == UiScreenMode.InGame &&
                                     !session.IsPauseMenuOpen &&
                                     !session.IsSettingsOpen &&
                                     !session.IsTransitionFading &&
                                     !session.IsOnboardingBlocking &&
                                     !StoreStartupLoadingWarmup.IsWarmingUp);

            if (IsChoiceModalOpen)
            {
                if (!isPlayableInGame || !population.IsProductQuestionPending(activeModalCustomerId))
                {
                    CloseChoiceModal(unpauseTimeout: true);
                }
                else
                {
                    HandleChoiceModalKeyboardShortcuts();
                }
            }

            if (activeQuestions.Count == 0) return;

            Camera activeCam = ResolvePlayerCamera();

            for (int i = activeQuestions.Count - 1; i >= 0; i--)
            {
                ActiveQuestionEntry entry = activeQuestions[i];
                if (!population.IsProductQuestionPending(entry.CustomerId))
                {
                    if (activeModalCustomerId == entry.CustomerId)
                    {
                        CloseChoiceModal(unpauseTimeout: false);
                    }
                    DestroyQuestionBubble(entry);
                    activeQuestions.RemoveAt(i);
                    continue;
                }

                if (population.TryGetPendingQuestionDetails(
                    entry.CustomerId,
                    out _,
                    out _,
                    out Transform liveCustomerTr,
                    out _,
                    out _,
                    out float remainingSeconds))
                {
                    if (entry.CustomerTransform == null && liveCustomerTr != null)
                    {
                        entry.CustomerTransform = liveCustomerTr;
                        AttachQuestionSpeechBubble(entry);
                    }
                    UpdateQuestionBubbleVisual(entry, activeCam, remainingSeconds);
                }
            }
        }

        /// <summary>
        /// StoreInventoryManager의 [E] 상호작용 루프에서 호출한다.
        /// 플레이어가 질문 중인 손님(사장/알바 누구에게 물었든)을 바라보면 [E] 안내 프롬프트를 반환한다.
        /// </summary>
        public bool TryGetLookedAtQuestionPrompt(Camera cam, out string prompt, out int customerId)
        {
            prompt = string.Empty;
            customerId = -1;

            if (IsChoiceModalOpen || population == null || population.IsPaused || activeQuestions.Count == 0)
            {
                return false;
            }

            if (cam == null) cam = ResolvePlayerCamera();
            if (cam == null) return false;

            Vector3 camPos = cam.transform.position;
            Vector3 camFwd = cam.transform.forward;

            ActiveQuestionEntry bestEntry = null;
            float bestScore = float.MaxValue;

            for (int i = 0; i < activeQuestions.Count; i++)
            {
                ActiveQuestionEntry entry = activeQuestions[i];
                if (entry.CustomerTransform == null) continue;
                if (!population.IsProductQuestionPending(entry.CustomerId)) continue;

                Vector3 chestPos = entry.CustomerTransform.position + Vector3.up * 1.20f;
                Vector3 toCustomer = chestPos - camPos;
                float dist = toCustomer.magnitude;
                if (dist > 3.6f || dist < 0.05f) continue;

                Vector3 dir = toCustomer / dist;
                float dot = Vector3.Dot(camFwd, dir);

                bool aimed = dot >= 0.66f || (dist <= 2.1f && dot >= 0.30f);
                if (!aimed) continue;

                float score = dist - dot * 1.4f;
                if (score < bestScore)
                {
                    bestScore = score;
                    bestEntry = entry;
                }
            }

            if (bestEntry == null) return false;

            customerId = bestEntry.CustomerId;
            prompt = $"[E]  손님 안내하기  ·  \"{bestEntry.KoreanItemName} 어디에 있나요?\"";
            return true;
        }

        /// <summary>
        /// AI 직원이 '손님 안내해' 명령을 수락했을 때 이동할 질문 손님 앞 NavMesh 좌표와 손님 ID를 반환한다.
        /// </summary>
        public bool TryGetNearestPendingQuestionForEmployee(
            Vector3 employeePos,
            out Vector3 approachPos,
            out int customerId)
        {
            approachPos = Vector3.zero;
            customerId = -1;

            if (population == null || activeQuestions.Count == 0)
            {
                return false;
            }

            ActiveQuestionEntry bestEntry = null;
            float bestScore = float.MaxValue;

            for (int i = 0; i < activeQuestions.Count; i++)
            {
                ActiveQuestionEntry entry = activeQuestions[i];
                if (!population.IsProductQuestionPending(entry.CustomerId)) continue;

                Transform custTr = entry.CustomerTransform;
                if (custTr == null &&
                    population.TryGetPendingQuestionDetails(entry.CustomerId, out _, out _, out Transform liveTr, out _, out _, out _))
                {
                    custTr = liveTr;
                    entry.CustomerTransform = liveTr;
                }
                if (custTr == null) continue;

                float dist = Vector3.Distance(employeePos, custTr.position);
                // 알바에게 직접 물은 손님이 있으면 소폭 우선, 그 외에는 가장 가까운 질문 손님
                float score = dist - (entry.AsksPlayer ? 0f : 1.5f);
                if (score < bestScore)
                {
                    bestScore = score;
                    bestEntry = entry;
                }
            }

            if (bestEntry == null || bestEntry.CustomerTransform == null)
            {
                return false;
            }

            Vector3 custPos = bestEntry.CustomerTransform.position;
            Vector3 towardEmp = employeePos - custPos;
            towardEmp.y = 0f;
            Vector3 dir = towardEmp.sqrMagnitude > 0.04f ? towardEmp.normalized : bestEntry.CustomerTransform.forward;
            Vector3 desired = custPos + dir * 1.10f;
            desired.y = employeePos.y;

            if (NavMesh.SamplePosition(desired, out NavMeshHit hit, 1.8f, NavMesh.AllAreas))
            {
                approachPos = hit.position;
            }
            else if (NavMesh.SamplePosition(custPos, out NavMeshHit fallbackHit, 1.8f, NavMesh.AllAreas))
            {
                approachPos = fallbackHit.position;
            }
            else
            {
                approachPos = desired;
            }

            customerId = bestEntry.CustomerId;
            return true;
        }

        /// <summary>
        /// AI 직원이 질문 손님 앞에 도착했을 때 호출되어 매대 위치를 안내하고 손님을 이동시킨다.
        /// </summary>
        public bool TryCompleteQuestionByEmployee(int customerId, Vector3 employeePos, NpcEmployeeAnimation employeeAnim)
        {
            if (population == null) return false;

            ActiveQuestionEntry entry = FindActiveQuestion(customerId);
            if (entry == null)
            {
                // 요청 이동 중 다른 손님이 대기 중이면 가장 가까운 대기 질문 손님으로 폴백
                for (int i = 0; i < activeQuestions.Count; i++)
                {
                    if (population.IsProductQuestionPending(activeQuestions[i].CustomerId))
                    {
                        entry = activeQuestions[i];
                        customerId = entry.CustomerId;
                        break;
                    }
                }
            }
            if (entry == null) return false;

            if (!population.TryResolveProductQuestionByEmployee(customerId, out Transform pickup, out bool inStock))
            {
                return false;
            }

            if (activeModalCustomerId == customerId)
            {
                CloseChoiceModal(unpauseTimeout: false);
            }
            RemoveQuestionEntryByCustomerId(customerId);

            NpcEmployeeAnimation animToUse = employeeAnim != null ? employeeAnim : employee;
            if (animToUse != null)
            {
                if (entry.CustomerTransform != null)
                {
                    Vector3 faceDir = entry.CustomerTransform.position - animToUse.transform.position;
                    faceDir.y = 0f;
                    if (faceDir.sqrMagnitude > 0.01f)
                    {
                        animToUse.transform.rotation = Quaternion.LookRotation(faceDir.normalized, Vector3.up);
                    }
                }

                if (pickup != null)
                {
                    animToUse.PlayPointOnce(pickup);
                }
            }

            if (inStock && pickup != null)
            {
                session?.AudioPlayer?.PlaySfx(StoreSfxId.WorkTaskComplete, 0.90f);
                if (hud != null)
                {
                    hud.AppendChatLog("알바", $"{entry.KoreanItemName}은(는) {entry.CorrectShelfNumber}번 매대에 있습니다. 저쪽이에요!", ChatLogSenderKind.Employee);
                    hud.AppendChatLog($"손님 {customerId}", $"감사합니다! {entry.CorrectShelfNumber}번 매대로 갈게요.", ChatLogSenderKind.Customer);
                }
                session?.PushCommandFeedback(
                    new VoiceCommandFeedback(
                        CommandFeedbackKind.Accepted,
                        string.Empty,
                        "EMPLOYEE_GUIDE_CUSTOMER",
                        $"[알바 안내 완료] 알바가 손님에게 {entry.KoreanItemName} 위치({entry.CorrectShelfNumber}번 매대)를 안내했습니다."),
                    playFeedbackSfx: false);
            }
            else
            {
                session?.AudioPlayer?.PlaySfx(StoreSfxId.ReactionComplain, 0.85f);
                if (hud != null)
                {
                    hud.AppendChatLog("알바", $"죄송합니다. 지금 {entry.KoreanItemName}은(는) 품절입니다.", ChatLogSenderKind.Employee);
                    hud.AppendChatLog($"손님 {customerId}", "아쉽네요, 다음에 올게요.", ChatLogSenderKind.Customer);
                }
                session?.PushCommandFeedback(
                    new VoiceCommandFeedback(
                        CommandFeedbackKind.Info,
                        string.Empty,
                        "EMPLOYEE_GUIDE_OUT_OF_STOCK",
                        $"[알바 품절 안내] {entry.KoreanItemName} 재고가 없어 알바가 품절을 안내했습니다."),
                    playFeedbackSfx: false);
            }

            return true;
        }

        public bool OpenQuestionChoiceModal(int customerId)
        {
            if (population == null || !population.IsProductQuestionPending(customerId))
            {
                return false;
            }

            ActiveQuestionEntry entry = FindActiveQuestion(customerId);
            if (entry == null)
            {
                return false;
            }

            EnsureChoiceModalCreated();
            if (modalRootObj == null) return false;

            if (activeModalCustomerId >= 0 && activeModalCustomerId != customerId)
            {
                population.SetQuestionTimeoutPaused(activeModalCustomerId, false);
            }

            activeModalCustomerId = customerId;
            population.SetQuestionTimeoutPaused(customerId, true);

            if (modalQuestionText != null)
            {
                modalQuestionText.text = $"손님 {entry.CustomerId} : \"[{entry.KoreanItemName}]이(가) 몇 번 매대에 있나요?\"";
            }
            if (modalSubHintText != null)
            {
                modalSubHintText.text = "매장 지도(Q)의 매대 번호(1~7번)를 참고해 선택하세요.  (클릭 / 숫자 1~7 / ESC 닫기)";
            }

            modalRootObj.SetActive(true);
            UiCrispTypographyUtility.ApplyToHierarchy(modalRootObj);

            if (modalLockLease == null && session != null)
            {
                modalLockLease = session.AcquireExternalModalLock("CustomerQuestionChoiceModal");
            }

            session?.AudioPlayer?.PlaySfx(StoreSfxId.UiPopupOpenClose, 0.85f);
            return true;
        }

        public void CloseChoiceModal(bool unpauseTimeout = true)
        {
            int closingId = activeModalCustomerId;
            activeModalCustomerId = -1;

            if (unpauseTimeout && closingId >= 0 && population != null)
            {
                population.SetQuestionTimeoutPaused(closingId, false);
            }

            if (modalRootObj != null && modalRootObj.activeSelf)
            {
                modalRootObj.SetActive(false);
            }

            if (modalLockLease != null)
            {
                modalLockLease.Dispose();
                modalLockLease = null;
            }
        }

        private void HandleShelfChoiceSelected(int shelfNumber)
        {
            if (activeModalCustomerId < 0 || population == null)
            {
                CloseChoiceModal(unpauseTimeout: false);
                return;
            }

            int customerId = activeModalCustomerId;
            ActiveQuestionEntry entry = FindActiveQuestion(customerId);
            if (entry == null)
            {
                CloseChoiceModal(unpauseTimeout: false);
                return;
            }

            int defIndex = shelfNumber - 1;
            if (defIndex < 0 || defIndex >= ShelfDefinitions.Length)
            {
                return;
            }

            ShelfChoiceDefinition chosen = ShelfDefinitions[defIndex];
            bool resolved = population.TryAnswerPlayerShelfChoice(
                customerId,
                chosen.ProductCategory,
                out bool matchedCategory,
                out bool inStock,
                out _);

            CloseChoiceModal(unpauseTimeout: false);
            RemoveQuestionEntryByCustomerId(customerId);

            if (!resolved)
            {
                return;
            }

            if (matchedCategory && inStock)
            {
                session?.AudioPlayer?.PlaySfx(StoreSfxId.WorkTaskComplete, 0.92f);
                if (hud != null)
                {
                    hud.AppendChatLog("사장", $"{entry.KoreanItemName}은(는) {chosen.ShelfNumber}번 매대에 있습니다.", ChatLogSenderKind.Player);
                    hud.AppendChatLog($"손님 {customerId}", $"감사합니다! {chosen.ShelfNumber}번 매대에서 바로 집어올게요.", ChatLogSenderKind.Customer);
                }
                session?.PushCommandFeedback(
                    new VoiceCommandFeedback(
                        CommandFeedbackKind.Accepted,
                        string.Empty,
                        "CUSTOMER_QUESTION_CORRECT",
                        $"[안내 성공] {entry.KoreanItemName} → {chosen.ShelfNumber}번 매대! 손님이 물건을 집어 계산하러 이동합니다."),
                    playFeedbackSfx: false);
            }
            else if (matchedCategory)
            {
                session?.AudioPlayer?.PlaySfx(StoreSfxId.ReactionComplain, 0.85f);
                if (hud != null)
                {
                    hud.AppendChatLog("사장", $"{chosen.ShelfNumber}번 매대인데, 죄송하지만 지금 {entry.KoreanItemName}은(는) 품절입니다.", ChatLogSenderKind.Player);
                    hud.AppendChatLog($"손님 {customerId}", "아쉽네요, 다음에 다시 올게요.", ChatLogSenderKind.Customer);
                }
                session?.PushCommandFeedback(
                    new VoiceCommandFeedback(
                        CommandFeedbackKind.Info,
                        string.Empty,
                        "CUSTOMER_QUESTION_OUT_OF_STOCK",
                        $"[품절 안내] {chosen.ShelfNumber}번 매대의 {entry.KoreanItemName} 재고가 없어 손님이 퇴장합니다."),
                    playFeedbackSfx: false);
            }
            else
            {
                session?.AudioPlayer?.PlaySfx(StoreSfxId.ReactionComplain, 0.95f);
                if (hud != null)
                {
                    hud.AppendChatLog("사장", $"{entry.KoreanItemName}은(는) {chosen.ShelfNumber}번 매대에 있습니다.", ChatLogSenderKind.Player);
                    hud.AppendChatLog($"손님 {customerId}", $"{chosen.ShelfNumber}번 매대엔 없는 것 같은데요...? 잘못 알려주셨네요, 그냥 나갈게요!", ChatLogSenderKind.Customer);
                }
                session?.PushCommandFeedback(
                    new VoiceCommandFeedback(
                        CommandFeedbackKind.SystemOrMoveError,
                        string.Empty,
                        "CUSTOMER_QUESTION_WRONG",
                        $"[안내 오답] {entry.KoreanItemName}은(는) {entry.CorrectShelfNumber}번 매대입니다! 잘못된 안내로 손님이 구매하지 않고 나갔습니다."),
                    playFeedbackSfx: false);
            }
        }

        private void HandleChoiceModalKeyboardShortcuts()
        {
            Keyboard kb = Keyboard.current;
            if (kb == null) return;

            if (kb.escapeKey.wasPressedThisFrame)
            {
                session?.AudioPlayer?.PlaySfx(StoreSfxId.UiClick, 0.8f);
                CloseChoiceModal(unpauseTimeout: true);
                return;
            }

            if (kb.digit1Key.wasPressedThisFrame || kb.numpad1Key.wasPressedThisFrame) { HandleShelfChoiceSelected(1); return; }
            if (kb.digit2Key.wasPressedThisFrame || kb.numpad2Key.wasPressedThisFrame) { HandleShelfChoiceSelected(2); return; }
            if (kb.digit3Key.wasPressedThisFrame || kb.numpad3Key.wasPressedThisFrame) { HandleShelfChoiceSelected(3); return; }
            if (kb.digit4Key.wasPressedThisFrame || kb.numpad4Key.wasPressedThisFrame) { HandleShelfChoiceSelected(4); return; }
            if (kb.digit5Key.wasPressedThisFrame || kb.numpad5Key.wasPressedThisFrame) { HandleShelfChoiceSelected(5); return; }
            if (kb.digit6Key.wasPressedThisFrame || kb.numpad6Key.wasPressedThisFrame) { HandleShelfChoiceSelected(6); return; }
            if (kb.digit7Key.wasPressedThisFrame || kb.numpad7Key.wasPressedThisFrame) { HandleShelfChoiceSelected(7); }
        }

        // =========================================================================
        // 질문 손님 머리 위 3D 말풍선
        // =========================================================================

        private void AttachQuestionSpeechBubble(ActiveQuestionEntry entry)
        {
            if (entry == null || entry.CustomerTransform == null) return;
            DestroyQuestionBubble(entry);

            GameObject bubbleObj = new GameObject($"CustomerQuestionBubble_{entry.CustomerId}", typeof(RectTransform), typeof(Canvas));
            bubbleObj.transform.SetParent(entry.CustomerTransform, false);
            bubbleObj.transform.localPosition = new Vector3(0f, 2.18f, 0f);

            Canvas canvas = bubbleObj.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.sortingOrder = 22;

            RectTransform rt = bubbleObj.GetComponent<RectTransform>();
            rt.sizeDelta = new Vector2(490f, 128f);
            rt.localScale = new Vector3(0.0026f, 0.0026f, 0.0026f);

            GameObject bgObj = new GameObject("BubbleBg", typeof(RectTransform), typeof(Image), typeof(Outline));
            bgObj.transform.SetParent(bubbleObj.transform, false);
            StretchFull(bgObj.GetComponent<RectTransform>());
            Image bgImg = bgObj.GetComponent<Image>();
            bgImg.color = new Color(0.07f, 0.12f, 0.22f, 0.94f);
            bgImg.raycastTarget = false;

            Outline outline = bgObj.GetComponent<Outline>();
            outline.effectColor = entry.AsksPlayer
                ? new Color(0.32f, 0.88f, 1.00f, 0.95f)
                : new Color(0.98f, 0.78f, 0.28f, 0.95f);
            outline.effectDistance = new Vector2(4f, -4f);

            Font uiFont = ResolveUiFont();

            GameObject line1Obj = new GameObject("QuestionText", typeof(RectTransform), typeof(Text));
            line1Obj.transform.SetParent(bgObj.transform, false);
            RectTransform l1Rt = line1Obj.GetComponent<RectTransform>();
            l1Rt.anchorMin = new Vector2(0f, 0.42f);
            l1Rt.anchorMax = new Vector2(1f, 1f);
            l1Rt.offsetMin = new Vector2(14f, 0f);
            l1Rt.offsetMax = new Vector2(-14f, -8f);
            Text l1 = line1Obj.GetComponent<Text>();
            l1.font = uiFont;
            l1.fontSize = 30;
            l1.fontStyle = FontStyle.Normal;
            l1.color = Color.white;
            l1.alignment = TextAnchor.MiddleCenter;
            l1.horizontalOverflow = HorizontalWrapMode.Wrap;
            l1.raycastTarget = false;
            l1.text = entry.AsksPlayer
                ? $"\"{entry.KoreanItemName} 어디에 있나요?\""
                : $"\"직원분, {entry.KoreanItemName} 어디에 있나요?\"";

            GameObject line2Obj = new GameObject("HintText", typeof(RectTransform), typeof(Text));
            line2Obj.transform.SetParent(bgObj.transform, false);
            RectTransform l2Rt = line2Obj.GetComponent<RectTransform>();
            l2Rt.anchorMin = new Vector2(0f, 0f);
            l2Rt.anchorMax = new Vector2(1f, 0.45f);
            l2Rt.offsetMin = new Vector2(14f, 6f);
            l2Rt.offsetMax = new Vector2(-14f, 0f);
            Text l2 = line2Obj.GetComponent<Text>();
            l2.font = uiFont;
            l2.fontSize = 23;
            l2.fontStyle = FontStyle.Normal;
            l2.color = new Color(1.00f, 0.88f, 0.34f, 1f);
            l2.alignment = TextAnchor.MiddleCenter;
            l2.raycastTarget = false;
            l2.text = "[E] 안내  ·  또는 알바에게 '안내해'";

            UiCrispTypographyUtility.ApplyToHierarchy(bubbleObj);

            entry.SpeechBubbleObj = bubbleObj;
            entry.BubbleLine1 = l1;
            entry.BubbleLine2 = l2;
        }

        private void UpdateQuestionBubbleVisual(ActiveQuestionEntry entry, Camera cam, float remainingSeconds)
        {
            if (entry == null || entry.SpeechBubbleObj == null) return;

            if (cam != null)
            {
                Vector3 toCam = entry.SpeechBubbleObj.transform.position - cam.transform.position;
                toCam.y = 0f;
                if (toCam.sqrMagnitude > 0.001f)
                {
                    entry.SpeechBubbleObj.transform.rotation = Quaternion.LookRotation(toCam.normalized, Vector3.up);
                }
            }

            if (entry.BubbleLine2 != null)
            {
                int sec = Mathf.Max(1, Mathf.CeilToInt(remainingSeconds));
                entry.BubbleLine2.text = activeModalCustomerId == entry.CustomerId
                    ? "매대 번호 선택 중..."
                    : $"[E] 안내 / '안내해'  ({sec}초)";
            }
        }

        private static void DestroyQuestionBubble(ActiveQuestionEntry entry)
        {
            if (entry != null && entry.SpeechBubbleObj != null)
            {
                Destroy(entry.SpeechBubbleObj);
                entry.SpeechBubbleObj = null;
                entry.BubbleLine1 = null;
                entry.BubbleLine2 = null;
            }
        }

        // =========================================================================
        // 몇 번 매대인지 선택지 UI 모달
        // =========================================================================

        private void EnsureChoiceModalCreated()
        {
            if (modalRootObj != null) return;

            modalCanvasObj = new GameObject(
                "CustomerQuestionChoiceCanvas",
                typeof(RectTransform),
                typeof(Canvas),
                typeof(CanvasScaler),
                typeof(GraphicRaycaster));
            modalCanvasObj.transform.SetParent(transform, false);

            Canvas canvas = modalCanvasObj.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 68;

            CanvasScaler scaler = modalCanvasObj.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;

            modalRootObj = new GameObject("QuestionChoiceDimBackdrop", typeof(RectTransform), typeof(Image));
            modalRootObj.transform.SetParent(modalCanvasObj.transform, false);
            StretchFull(modalRootObj.GetComponent<RectTransform>());
            Image backdrop = modalRootObj.GetComponent<Image>();
            backdrop.color = new Color(0.02f, 0.04f, 0.08f, 0.58f);
            backdrop.raycastTarget = true;

            GameObject cardObj = new GameObject("ChoiceCard", typeof(RectTransform), typeof(Image), typeof(Outline), typeof(Shadow));
            cardObj.transform.SetParent(modalRootObj.transform, false);
            RectTransform cardRt = cardObj.GetComponent<RectTransform>();
            cardRt.anchorMin = new Vector2(0.5f, 0.5f);
            cardRt.anchorMax = new Vector2(0.5f, 0.5f);
            cardRt.pivot = new Vector2(0.5f, 0.5f);
            cardRt.anchoredPosition = Vector2.zero;
            cardRt.sizeDelta = new Vector2(780f, 520f);

            Image cardBg = cardObj.GetComponent<Image>();
            cardBg.color = new Color(0.08f, 0.12f, 0.20f, 0.97f);
            cardBg.raycastTarget = true;

            Outline cardOutline = cardObj.GetComponent<Outline>();
            cardOutline.effectColor = new Color(0.32f, 0.84f, 1.00f, 0.85f);
            cardOutline.effectDistance = new Vector2(2f, -2f);

            Shadow cardShadow = cardObj.GetComponent<Shadow>();
            cardShadow.effectColor = new Color(0f, 0f, 0f, 0.55f);
            cardShadow.effectDistance = new Vector2(6f, -8f);

            Font uiFont = ResolveUiFont();

            GameObject headerObj = new GameObject("Header", typeof(RectTransform), typeof(Image));
            headerObj.transform.SetParent(cardObj.transform, false);
            RectTransform headerRt = headerObj.GetComponent<RectTransform>();
            headerRt.anchorMin = new Vector2(0f, 1f);
            headerRt.anchorMax = new Vector2(1f, 1f);
            headerRt.pivot = new Vector2(0.5f, 1f);
            headerRt.anchoredPosition = Vector2.zero;
            headerRt.sizeDelta = new Vector2(0f, 64f);
            headerObj.GetComponent<Image>().color = new Color(0.11f, 0.19f, 0.32f, 1f);

            Text headerTxt = CreateUiText("HeaderTitle", headerObj.transform, uiFont, "손님 상품 위치 문의", 30, FontStyle.Normal, new Color(1.00f, 0.88f, 0.36f, 1f), TextAnchor.MiddleCenter);
            StretchFull(headerTxt.rectTransform);

            GameObject qBoxObj = new GameObject("QuestionBox", typeof(RectTransform), typeof(Image));
            qBoxObj.transform.SetParent(cardObj.transform, false);
            RectTransform qBoxRt = qBoxObj.GetComponent<RectTransform>();
            qBoxRt.anchorMin = new Vector2(0.5f, 1f);
            qBoxRt.anchorMax = new Vector2(0.5f, 1f);
            qBoxRt.pivot = new Vector2(0.5f, 1f);
            qBoxRt.anchoredPosition = new Vector2(0f, -82f);
            qBoxRt.sizeDelta = new Vector2(716f, 88f);
            qBoxObj.GetComponent<Image>().color = new Color(0.05f, 0.08f, 0.14f, 0.92f);

            modalQuestionText = CreateUiText("QuestionLabel", qBoxObj.transform, uiFont, string.Empty, 25, FontStyle.Normal, Color.white, TextAnchor.MiddleCenter);
            modalQuestionText.horizontalOverflow = HorizontalWrapMode.Wrap;
            RectTransform mqRt = modalQuestionText.rectTransform;
            mqRt.anchorMin = Vector2.zero;
            mqRt.anchorMax = Vector2.one;
            mqRt.offsetMin = new Vector2(18f, 6f);
            mqRt.offsetMax = new Vector2(-18f, -6f);

            modalSubHintText = CreateUiText("SubHintLabel", cardObj.transform, uiFont, string.Empty, 18, FontStyle.Normal, new Color(0.72f, 0.84f, 0.96f, 0.95f), TextAnchor.MiddleCenter);
            RectTransform shRt = modalSubHintText.rectTransform;
            shRt.anchorMin = new Vector2(0.5f, 1f);
            shRt.anchorMax = new Vector2(0.5f, 1f);
            shRt.pivot = new Vector2(0.5f, 1f);
            shRt.anchoredPosition = new Vector2(0f, -180f);
            shRt.sizeDelta = new Vector2(716f, 30f);

            const float btnW = 166f;
            const float btnH = 82f;
            const float gapX = 16f;
            const float gapY = 18f;

            for (int i = 0; i < ShelfDefinitions.Length; i++)
            {
                int shelfNum = ShelfDefinitions[i].ShelfNumber;
                bool topRow = i < 4;
                int colsInRow = topRow ? 4 : 3;
                int colIdx = topRow ? i : (i - 4);
                float totalRowWidth = colsInRow * btnW + (colsInRow - 1) * gapX;
                float x = -totalRowWidth * 0.5f + btnW * 0.5f + colIdx * (btnW + gapX);
                float y = topRow ? -232f : (-232f - btnH - gapY);

                CreateShelfChoiceButton(cardObj.transform, uiFont, shelfNum, new Vector2(x, y), new Vector2(btnW, btnH));
            }

            GameObject closeBtnObj = new GameObject("Btn_CloseQuestionModal", typeof(RectTransform), typeof(Image), typeof(Button));
            closeBtnObj.transform.SetParent(cardObj.transform, false);
            RectTransform closeRt = closeBtnObj.GetComponent<RectTransform>();
            closeRt.anchorMin = new Vector2(0.5f, 0f);
            closeRt.anchorMax = new Vector2(0.5f, 0f);
            closeRt.pivot = new Vector2(0.5f, 0f);
            closeRt.anchoredPosition = new Vector2(0f, 22f);
            closeRt.sizeDelta = new Vector2(220f, 48f);

            Image closeImg = closeBtnObj.GetComponent<Image>();
            closeImg.color = new Color(0.28f, 0.32f, 0.40f, 0.96f);

            Button closeBtn = closeBtnObj.GetComponent<Button>();
            closeBtn.targetGraphic = closeImg;
            Navigation nav = closeBtn.navigation;
            nav.mode = Navigation.Mode.None;
            closeBtn.navigation = nav;
            closeBtn.onClick.AddListener(() =>
            {
                session?.AudioPlayer?.PlaySfx(StoreSfxId.UiClick, 0.8f);
                CloseChoiceModal(unpauseTimeout: true);
            });

            Text closeTxt = CreateUiText("Label", closeBtnObj.transform, uiFont, "잠시 닫기 (ESC)", 20, FontStyle.Normal, Color.white, TextAnchor.MiddleCenter);
            StretchFull(closeTxt.rectTransform);

            modalRootObj.SetActive(false);
        }

        private void CreateShelfChoiceButton(Transform parent, Font font, int shelfNumber, Vector2 topCenterOffset, Vector2 size)
        {
            GameObject btnObj = new GameObject($"Btn_Shelf_{shelfNumber}", typeof(RectTransform), typeof(Image), typeof(Button), typeof(Outline));
            btnObj.transform.SetParent(parent, false);
            RectTransform rt = btnObj.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 1f);
            rt.anchorMax = new Vector2(0.5f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.anchoredPosition = topCenterOffset;
            rt.sizeDelta = size;

            Image img = btnObj.GetComponent<Image>();
            img.color = new Color(0.14f, 0.26f, 0.44f, 0.98f);

            Outline outline = btnObj.GetComponent<Outline>();
            outline.effectColor = new Color(0.42f, 0.78f, 1.00f, 0.78f);
            outline.effectDistance = new Vector2(1.5f, -1.5f);

            Button btn = btnObj.GetComponent<Button>();
            btn.targetGraphic = img;
            Navigation nav = btn.navigation;
            nav.mode = Navigation.Mode.None;
            btn.navigation = nav;
            ColorBlock colors = btn.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(1.18f, 1.26f, 1.38f, 1f);
            colors.pressedColor = new Color(0.82f, 0.90f, 1.00f, 1f);
            btn.colors = colors;

            int capturedNumber = shelfNumber;
            btn.onClick.AddListener(() => HandleShelfChoiceSelected(capturedNumber));

            Text label = CreateUiText(
                "Label",
                btnObj.transform,
                font,
                $"[{shelfNumber}]  {shelfNumber}번 매대",
                24,
                FontStyle.Normal,
                Color.white,
                TextAnchor.MiddleCenter);
            StretchFull(label.rectTransform);
        }

        // =========================================================================
        // Helpers
        // =========================================================================

        private bool IsPlayerRespondent(Transform respondent)
        {
            if (respondent == null) return true;
            if (playerTarget != null && (respondent == playerTarget || respondent.IsChildOf(playerTarget)))
            {
                return true;
            }
            if (employee != null && (respondent == employee.transform || respondent.IsChildOf(employee.transform)))
            {
                return false;
            }
            return string.Equals(respondent.name, "PlayerRig", StringComparison.OrdinalIgnoreCase);
        }

        private ActiveQuestionEntry FindActiveQuestion(int customerId)
        {
            for (int i = 0; i < activeQuestions.Count; i++)
            {
                if (activeQuestions[i].CustomerId == customerId)
                {
                    return activeQuestions[i];
                }
            }
            return null;
        }

        private void RemoveQuestionEntryByCustomerId(int customerId)
        {
            for (int i = activeQuestions.Count - 1; i >= 0; i--)
            {
                if (activeQuestions[i].CustomerId == customerId)
                {
                    DestroyQuestionBubble(activeQuestions[i]);
                    activeQuestions.RemoveAt(i);
                }
            }
        }

        private void ClearAllActiveQuestions()
        {
            for (int i = 0; i < activeQuestions.Count; i++)
            {
                DestroyQuestionBubble(activeQuestions[i]);
            }
            activeQuestions.Clear();
        }

        private static StoreItemCategory ToStoreItemCategory(ProductCategory cat)
        {
            switch (cat)
            {
                case ProductCategory.Drink: return StoreItemCategory.Drink;
                case ProductCategory.Snack: return StoreItemCategory.Snack;
                case ProductCategory.Ramen: return StoreItemCategory.Ramen;
                case ProductCategory.Daily: return StoreItemCategory.Daily;
                case ProductCategory.IceCream: return StoreItemCategory.IceCream;
                case ProductCategory.FreshFood: return StoreItemCategory.FreshFood;
                case ProductCategory.Cigarette: return StoreItemCategory.Cigarette;
                default: return StoreItemCategory.Drink;
            }
        }

        public static int GetShelfNumberForCategory(StoreItemCategory category)
        {
            for (int i = 0; i < ShelfDefinitions.Length; i++)
            {
                if (ShelfDefinitions[i].StoreCategory == category)
                {
                    return ShelfDefinitions[i].ShelfNumber;
                }
            }
            return 1;
        }

        private static ProductCategory InferProductCategoryFromName(string rawName)
        {
            if (string.IsNullOrWhiteSpace(rawName)) return ProductCategory.Drink;
            string clean = StripVariantSuffix(rawName);
            List<StoreItemRecord> defaults = StoreInventoryCatalog.CreateDefaultKoreanStoreItems();
            for (int i = 0; i < defaults.Count; i++)
            {
                if (string.Equals(defaults[i].ItemId, clean, StringComparison.OrdinalIgnoreCase))
                {
                    return (ProductCategory)(int)defaults[i].Category;
                }
            }
            return ProductCategory.Drink;
        }

        private static string ResolveKoreanItemDisplayName(StoreItemCategory category, string rawProductName, int customerId)
        {
            EnsureCategoryItemNameCache();

            if (cachedCategoryItemNames.TryGetValue(category, out List<string> names) && names.Count > 0)
            {
                int idx = Mathf.Abs(customerId * 7 + (rawProductName != null ? rawProductName.Length * 3 : 0)) % names.Count;
                return names[idx];
            }

            return StoreInventoryCatalog.GetCategoryLabelKorean(category);
        }

        private static void EnsureCategoryItemNameCache()
        {
            if (cachedCategoryItemNames != null) return;
            cachedCategoryItemNames = new Dictionary<StoreItemCategory, List<string>>();
            List<StoreItemRecord> all = StoreInventoryCatalog.CreateDefaultKoreanStoreItems();
            for (int i = 0; i < all.Count; i++)
            {
                StoreItemRecord item = all[i];
                if (!cachedCategoryItemNames.TryGetValue(item.Category, out List<string> list))
                {
                    list = new List<string>();
                    cachedCategoryItemNames[item.Category] = list;
                }
                if (!string.IsNullOrWhiteSpace(item.DisplayName) && !list.Contains(item.DisplayName))
                {
                    list.Add(item.DisplayName);
                }
            }
        }

        private static string StripVariantSuffix(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return string.Empty;
            int hashIdx = raw.IndexOf('#');
            return hashIdx >= 0 ? raw.Substring(0, hashIdx).Trim() : raw.Trim();
        }

        private static Camera ResolvePlayerCamera()
        {
            Camera mainCam = Camera.main;
            if (mainCam != null &&
                mainCam.isActiveAndEnabled &&
                mainCam.gameObject.name != "LobbyOverviewCamera" &&
                mainCam.gameObject.name != "PosSettlementCamera" &&
                mainCam.gameObject.name != "EndingCinematicCamera")
            {
                return mainCam;
            }

            Camera[] all = Camera.allCameras;
            for (int i = 0; i < all.Length; i++)
            {
                Camera c = all[i];
                if (c != null &&
                    c.isActiveAndEnabled &&
                    c.targetTexture == null &&
                    c.gameObject.name != "LobbyOverviewCamera" &&
                    c.gameObject.name != "PosSettlementCamera" &&
                    c.gameObject.name != "EndingCinematicCamera")
                {
                    return c;
                }
            }

            return mainCam;
        }

        private static Font ResolveUiFont()
        {
            // 손글씨(KyoboHandwriting) 대신 선명한 UI 본문 폰트(BusanDandiMyeongjo / NotoSansKR)를 우선 선택해 모달 글자 뭉개짐을 방지한다.
            Text[] allTexts = FindObjectsByType<Text>(FindObjectsInactive.Include);
            Font fallbackFont = null;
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
                    if (fallbackFont == null) fallbackFont = f;
                }
            }

            if (fallbackFont != null) return fallbackFont;

            Font loaded = Resources.Load<Font>("Fonts/NotoSansKR-Regular");
            if (loaded != null) return loaded;

            return Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        }

        private static Text CreateUiText(
            string name,
            Transform parent,
            Font font,
            string text,
            int fontSize,
            FontStyle style,
            Color color,
            TextAnchor alignment)
        {
            GameObject obj = new GameObject(name, typeof(RectTransform), typeof(Text));
            obj.transform.SetParent(parent, false);
            Text txt = obj.GetComponent<Text>();
            txt.font = font;
            txt.text = text;
            txt.fontSize = fontSize;
            txt.fontStyle = style;
            txt.color = color;
            txt.alignment = alignment;
            txt.raycastTarget = false;
            return txt;
        }

        private static void StretchFull(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
        }
    }
}
