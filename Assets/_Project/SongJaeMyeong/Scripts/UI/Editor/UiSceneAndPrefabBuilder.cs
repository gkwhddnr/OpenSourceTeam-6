using System;
using System.Collections.Generic;
using System.IO;
using OpenSourceTeam6.Customers.Unity;
using OpenSourceTeam6.Movement.Unity;
using OpenSourceTeam6.Time.Unity;
using OpenSourceTeam6.UI.Core;
using OpenSourceTeam6.UI.Unity;
using Unity.AI.Navigation;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace OpenSourceTeam6.UI.Editor
{
    using Camera = UnityEngine.Camera;
    public static class UiSceneAndPrefabBuilder
    {
        private const string MenuPath = "OpenSourceTeam6/UI/Create Initial UI Scene And Prefab";
        private const string ApplyFontMenuPath = "OpenSourceTeam6/UI/Apply Custom Font And Transparent Lobby Buttons";
        private const string UiAssetDir = "Assets/_Project/SongJaeMyeong/Assets/UI";
        private const string AudioAssetDir = "Assets/_Project/SongJaeMyeong/Assets/Audio";
        private const string FontAssetDir = "Assets/_Project/SongJaeMyeong/Assets/Fonts";
        private const string PrimaryFontPath = FontAssetDir + "/Cafe24Behappy.ttf";
        private const string KoreanFallbackFontPath = FontAssetDir + "/BusanDandiMyeongjoM.ttf";
        private const string PaperHandwritingFontPath = FontAssetDir + "/KyoboHandwriting2025lyb.ttf";
        private const string WhiteSpritePath = UiAssetDir + "/Spr_WhiteFill.png";
        private const string PortraitSpritePath = UiAssetDir + "/Spr_PortraitSilhouette.png";
        private const string ResumeClipboardSpritePath = UiAssetDir + "/Spr_ResumeClipboard.png";
        private const string PostItSpritePath = UiAssetDir + "/Spr_PostItNote.png";
        private const string StoreMapBlueprintSpritePath = UiAssetDir + "/Spr_StoreMapBlueprint.png";
        private const string MapFoldedIconSpritePath = UiAssetDir + "/Spr_MapFoldedIcon.png";
        private const string ResourcesMapBlueprintSpritePath = "Assets/_Project/SongJaeMyeong/Resources/UI/Spr_StoreMapBlueprint.png";
        private const string ResourcesMapFoldedIconSpritePath = "Assets/_Project/SongJaeMyeong/Resources/UI/Spr_MapFoldedIcon.png";
        private const string SmoothRectSpritePath = UiAssetDir + "/Spr_UiSmoothRect.png";
        private const string PanelCardSpritePath = UiAssetDir + "/Spr_UiPanelCard.png";
        private const string ButtonDepthSpritePath = UiAssetDir + "/Spr_UiButtonDepth.png";
        private const string InputBoxSpritePath = UiAssetDir + "/Spr_UiInputBox.png";
        private const string BarTrackSpritePath = UiAssetDir + "/Spr_UiBarTrack.png";
        private const string SliderHandleSpritePath = UiAssetDir + "/Spr_UiSliderHandle.png";
        private const string PrefabPath = "Assets/_Project/SongJaeMyeong/Prefabs/PF_StoreUIRoot.prefab";
        private const string WorldUiPrefabPath = "Assets/_Project/SongJaeMyeong/Prefabs/PF_EmployeeWorldStatusUI.prefab";
        private const string WorkScenePath = "Assets/_Project/SongJaeMyeong/Scenes/SJM_UI_Work.unity";
        private const string ConvenienceStoreMapScenePath = "Assets/_Project/LeeSeungJae/Scenes/CompleteIntegratedConvenienceStore.unity";
        private const string FallbackConvenienceStoreMapScenePath = "Assets/_Project/LeeSeungJae/Scenes/IntegratedConvenienceStore.unity";
        private const string LegacyConvenienceStoreMapScenePath = "Assets/_Project/LeeSeungJae/Scenes/KoreanConvenienceStore.unity";
        private const string EmployeeMovementProfilePath = "Assets/_Project/HaJongUk/Assets/Settings/DefaultMovement.asset";
        private const string WhisperModelAssetPath = "Assets/_Project/LeeSeungJae/Assets/ggml-large-v3-turbo-q5_0.bin";
        private const string WhisperGpuPrefabPath = "Assets/_Project/LeeSeungJae/Prefabs/WhisperGpuManager.prefab";
        private const string VoiceIntegrationRootName = "OpenAI Voice Integration";
        private const string EmployeeUniformMatPath = "Assets/_Project/LeeSeungJae/Assets/ConvenienceStoreMaterials/Green.mat";
        private const string PlayerRigPrefabPath = "Assets/_Project/HaJongUk/Prefabs/PlayerRig.prefab";
        private const string PlayerVisualMatPath = "Assets/_Project/LeeSeungJae/Assets/ConvenienceStoreMaterials/Orange.mat";
        private const string ManualCubeMatPath = "Assets/_Project/LeeSeungJae/Assets/ConvenienceStoreMaterials/Yellow.mat";
        private const string ManualSpineMatPath = "Assets/_Project/LeeSeungJae/Assets/ConvenienceStoreMaterials/Dark.mat";
        private const string CustomerCapsulePrefabPath = "Assets/_Project/HaJongUk/Scenes/HJU_CustomerNpc_Test/CustomerCapsule.prefab";
        private const string PedestrianCapsulePrefabPath = "Assets/_Project/HaJongUk/Scenes/HJU_CustomerNpc_Test/PedestrianCapsule.prefab";
        private const string AnimatedCustomerPrefabPath = "Assets/_Project/HaJongUk/Prefabs/AnimatedNpc/HJU_AnimatedCustomer.prefab";
        private const string AnimatedPedestrianPrefabPath = "Assets/_Project/HaJongUk/Prefabs/AnimatedNpc/HJU_AnimatedPedestrian.prefab";
        private const string StoreCharacterRosterPath = "Assets/_Project/HaJongUk/Assets/CharacterAnimation/HJU_StoreCharacterRoster.asset";
        private const string EmployeeSkeletonPrefabPath = "Assets/ThirdParty/polyperfect/Low Poly Animated People/- Prefabs/man_paramedic.prefab";
        private const string PlayerAstronautPrefabPath = "Assets/ThirdParty/polyperfect/Low Poly Animated People/- Prefabs/man_astronaut.prefab";
        private const string StoreCharacterControllerPath = "Assets/_Project/HaJongUk/Assets/CharacterAnimation/HJU_StoreCharacter.controller";
        private const string LobbyAssetDir = "Assets/_Project/SongJaeMyeong/Assets/Lobby";
        private const string LobbyCrouchControllerPath = LobbyAssetDir + "/SJM_LobbyCrouchSmoking.controller";
        private const string LobbySittingAnimFbxPath = "Assets/ThirdParty/polyperfect/Low Poly Animated People/- Animations/Common_Animations/Common_Animation_Set.fbx";
        private const string LobbySittingClipName = "Sitting_Bench_Idle";
        private const string LobbyCrouchAnimFbxPath = "Assets/ThirdParty/polyperfect/Low Poly Animated People/- Animations/In Place/Idles/Idle_Crouching.fbx";
        private const string LobbyHeroPrefabPath = "Assets/ThirdParty/polyperfect/Low Poly Animated People/- Prefabs/man_casual.prefab";
        private const string LobbyHeroFallbackPrefabPath = "Assets/ThirdParty/polyperfect/Low Poly Animated People/- Prefabs/woman_casual.prefab";
        private const string LobbyExteriorStageName = "Lobby_ExteriorStage";
        private const string LobbyHeroRootName = "Lobby_HeroCharacter";
        private const string LobbyChairRootName = "Lobby_OutdoorChair";
        private const string CustomerProductPrefabPath = "Assets/_Project/HaJongUk/Scenes/HJU_CustomerNpc_Test/ProductBox.prefab";
        private const string CounterMonitorPrefabPath = "Assets/ThirdParty/Shared/JustPlay/\u0421omputer devices/Prefabs/Monitor 2.prefab";
        private const string CounterMonitorPrefabGuid = "a7c8d5abfd365bc49914ef428ffdc098";
        private const string CounterCashRegisterPrefabPath = "Assets/ThirdParty/Shared/RetroStyleGames/GasStation/Prefabs/P_RSG_CashRegister.prefab";
        private const string CounterCashRegisterPrefabGuid = "b0cfac3eebc9cc14aab6be8839e98798";
        private const string CounterManualBookPrefabPath = "Assets/ThirdParty/Shared/DanielRiches/BooksEssentials/Prefabs/BookBasicOpenWriting_1.prefab";
        private const string CounterManualBookPrefabGuid = "c61827d91f5a9c44ea72b18d305cf783";
        private const string CounterManualBookFallbackPrefabPath = "Assets/ThirdParty/Shared/DanielRiches/BooksEssentials/Prefabs/BookBasicOpenWriting.prefab";
        private const string CounterManualBookFallbackPrefabGuid = "dbfd22a19f49eeb4f90b69c31511ae3c";
        private const string PosReceiptPagePrefabPath = "Assets/ThirdParty/Shared/DanielRiches/BooksEssentials/Prefabs/BookPageWriting.prefab";
        private const string PosReceiptPagePrefabGuid = "4421dcd12f4a79f4597a43cb1179da2d";

        private static readonly Vector3 UnifiedMonitorPos = new Vector3(-5.96f, 1.04f, -2.36f);
        private static readonly Vector3 UnifiedMonitorEuler = new Vector3(0f, 192f, 0f);
        private static readonly Vector3 UnifiedRegisterPos = new Vector3(-6.52f, 1.04f, -2.40f);
        private static readonly Vector3 UnifiedRegisterEuler = new Vector3(0f, 8f, 0f);
        private static readonly Vector3 UnifiedManualPos = new Vector3(-5.30f, 1.042f, -2.42f);
        private static readonly Vector3 UnifiedManualEuler = new Vector3(0f, -14f, 0f);
        private static readonly Vector3 UnifiedPlayerSpawnPos = new Vector3(-5.30f, 0f, -3.08f);
        private static readonly Vector3 UnifiedPlayerSpawnEuler = Vector3.zero;
        private static readonly Vector3 UnifiedCheckoutPos = new Vector3(-6.20f, 0f, -1.55f);
        private static readonly Vector3 UnifiedCheckoutLookPos = new Vector3(-6.24f, 1.35f, -2.38f);
        private static readonly Vector3 UnifiedCheckoutItemSpotPos = new Vector3(-6.20f, 1.04f, -2.06f);
        private static readonly Vector3 UnifiedEmployeeCashierPos = new Vector3(-6.155f, 0f, -3.10f);
        private const int UnifiedCheckoutQueueSlotCount = 8;

        private static readonly HashSet<string> ConvenienceStoreEnvironmentRoots = new HashSet<string>(StringComparer.Ordinal)
        {
            "Architecture",
            "Storefront",
            "WalkIn_and_Storage",
            "Snack_Shelf",
            "Ramen_Shelf",
            "DailyGoods_Shelf",
            "IceCream_Freezer",
            "Checkout_1",
            "Checkout_2",
            "HotFood",
            "ATM_and_Bin",
            "Table_and_Stools",
            "Outdoor_View"
        };

        private static Sprite _panelCardSprite;
        private static Sprite _buttonDepthSprite;
        private static Sprite _inputBoxSprite;
        private static Sprite _barTrackSprite;
        private static Sprite _sliderHandleSprite;
        private static Sprite _resumeClipboardSprite;
        private static Sprite _postItNoteSprite;
        private static Sprite _smoothRectSprite;

        private static bool IsSeungjaeIntegratedSceneActive()
        {
            return GameObject.Find("Street Backdrop") != null ||
                   Object.FindAnyObjectByType<CharacterCustomizationPanel>(FindObjectsInactive.Include) != null;
        }

        [InitializeOnLoadMethod]
        private static void AutoSyncUiIfEndingPanelMissing()
        {
            EditorSceneManager.sceneOpened -= OnEditorSceneOpened;
            EditorSceneManager.sceneOpened += OnEditorSceneOpened;

            EditorApplication.delayCall += () =>
            {
                if (EditorApplication.isPlayingOrWillChangePlaymode ||
                    EditorApplication.isCompiling ||
                    EditorApplication.isUpdating)
                {
                    return;
                }

                GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
                GameObject worldPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(WorldUiPrefabPath);
                Font targetKoreanFont = ResolvePrimaryUiFont();
                Font targetPaperFont = ResolvePaperHandwritingFont(targetKoreanFont);
                Scene activeScene = SceneManager.GetActiveScene();
                bool isSeungjaeIntegrated = activeScene.IsValid() && IsSeungjaeIntegratedSceneActive();
                bool isWorkSceneMissingEnvironment =
                    !isSeungjaeIntegrated &&
                    activeScene.IsValid() &&
                    activeScene.path == WorkScenePath &&
                    (Object.FindAnyObjectByType<TimeEnvironmentController>() == null ||
                     (HasConvenienceStoreMapScene() &&
                      (GameObject.Find("ConvenienceStore_Map") == null ||
                       GameObject.Find("Counter_ManualCube") == null ||
                       GameObject.Find("Counter_PosMonitorRoot") == null ||
                       GameObject.Find("CounterMonitorScreenCanvas") == null ||
                       GameObject.Find("LobbyOverviewCamera") == null ||
                       GameObject.Find("PosSettlementStage") == null ||
                       GameObject.Find(VoiceIntegrationRootName) == null ||
                       Object.FindAnyObjectByType<EmployeeMovementController>() == null ||
                       Object.FindAnyObjectByType<StoreInventoryManager>() == null ||
                       (ConvenienceStoreProductPopulator.HasSellableAssetsImported() &&
                        ConvenienceStoreProductPopulator.NeedsProductShelfRefresh(GameObject.Find(ConvenienceStoreProductPopulator.PopulatedMarkerName))) ||
                       Object.FindAnyObjectByType<PlayerRigController>() == null)));

                bool needsFontOrLobbyRefresh = !isSeungjaeIntegrated &&
                                               NeedsFontOrTransparentLobbySync(prefab, worldPrefab, targetKoreanFont, targetPaperFont);

                if (prefab == null ||
                    prefab.transform.Find("EndingPanel") == null ||
                    prefab.transform.Find("EmployeeSettlementPanel") == null ||
                    isWorkSceneMissingEnvironment ||
                    needsFontOrLobbyRefresh)
                {
                    BuildUiPrefabAndWorkScene();
                    return;
                }

                EnsurePrefabTimerTextWidth(prefab);
                SyncAudioClipsOnPrefabAndActiveScene(prefab);
                if (isSeungjaeIntegrated)
                {
                    return;
                }

                SyncBookAndReceiptModelsOnActiveScene();
                SyncAnimatedCustomerNpcSystemOnActiveScene();
                SyncUnifiedSharedCounterOnActiveScene();
                SyncAnimatedEmployeeSkeletonOnActiveScene();
                SyncPlayerAstronautAndWhisperOnActiveScene();
                SyncExteriorLobbyStageOnActiveScene();
            };
        }

        private static bool NeedsFontOrTransparentLobbySync(
            GameObject uiPrefab,
            GameObject worldPrefab,
            Font targetFont,
            Font targetPaperFont)
        {
            if (uiPrefab == null || worldPrefab == null) return true;

            Transform startBtnTr = uiPrefab.transform.Find("LobbyPanel/StartGameButton");
            Image startBtnImg = startBtnTr != null ? startBtnTr.GetComponent<Image>() : null;
            if (startBtnImg != null && startBtnImg.color.a > 0.01f)
            {
                return true;
            }

            if (File.Exists(ResumeClipboardSpritePath) &&
                uiPrefab.transform.Find("PersonaSetupPanel/ResumeClipboard") == null)
            {
                return true;
            }

            if (uiPrefab.transform.Find("EmployeeSettlementPanel/EmployeeSettlementPaper/PaperContentArea/PaperContent2x") == null)
            {
                return true;
            }

            if (File.Exists(ResourcesMapBlueprintSpritePath))
            {
                TextureImporter mapImporter = AssetImporter.GetAtPath(ResourcesMapBlueprintSpritePath) as TextureImporter;
                if (mapImporter == null || mapImporter.textureType != TextureImporterType.Sprite)
                {
                    return true;
                }
            }

            Transform topStoreBar = uiPrefab.transform.Find("InGameHud/TopStoreBar");
            if (topStoreBar != null && topStoreBar.gameObject.activeSelf)
            {
                return true;
            }

            if (uiPrefab.transform.Find("InGameHud/VoiceFeedbackDock/PostItContent") != null ||
                uiPrefab.transform.Find("InGameHud/VoiceFeedbackDock/VoiceDockContent") == null ||
                !File.Exists(SmoothRectSpritePath))
            {
                return true;
            }

            if (File.Exists(PostItSpritePath))
            {
                TextureImporter postItImporter = AssetImporter.GetAtPath(PostItSpritePath) as TextureImporter;
                if (postItImporter != null &&
                    (!postItImporter.mipmapEnabled ||
                     postItImporter.filterMode != FilterMode.Trilinear ||
                     postItImporter.textureCompression != TextureImporterCompression.Uncompressed))
                {
                    return true;
                }
            }

            StoreAudioManager prefabAudio = uiPrefab.GetComponent<StoreAudioManager>();
            if (prefabAudio != null)
            {
                SerializedObject audioSo = new SerializedObject(prefabAudio);
                SerializedProperty bgmVolProp = audioSo.FindProperty("_initialBgmVolume");
                if (bgmVolProp != null && bgmVolProp.floatValue > 0.35f)
                {
                    return true;
                }
            }

            Transform sensSliderTr = uiPrefab.transform.Find("SettingsPanel/SettingsCard/마우스 감도_Slider");
            Slider sensSlider = sensSliderTr != null ? sensSliderTr.GetComponent<Slider>() : null;
            if (sensSlider != null && sensSlider.maxValue < 2.5f)
            {
                return true;
            }

            Transform pausePanelTr = uiPrefab.transform.Find("PausePanel");
            if (pausePanelTr == null ||
                pausePanelTr.Find("PauseCard") != null ||
                pausePanelTr.GetComponent<PausePanelPresenter>() == null)
            {
                return true;
            }

            if (uiPrefab.transform.Find("SettlementPanel/PosClickAreaButton") == null ||
                uiPrefab.transform.Find("EmployeeSettlementPanel") == null)
            {
                return true;
            }

            if (targetFont != null)
            {
                Transform titleTr = uiPrefab.transform.Find("LobbyPanel/TitleGroup/TitleText");
                Text titleText = titleTr != null ? titleTr.GetComponent<Text>() : null;
                if (titleText != null && titleText.font != targetFont)
                {
                    return true;
                }

                Text worldText = worldPrefab.GetComponentInChildren<Text>(true);
                if (worldText != null && worldText.font != targetFont)
                {
                    return true;
                }
            }

            if (targetPaperFont != null)
            {
                Transform resumeTitleTr = uiPrefab.transform.Find("PersonaSetupPanel/ResumeClipboard/PaperContentArea/ResumeTitleText");
                Text resumeTitleText = resumeTitleTr != null ? resumeTitleTr.GetComponent<Text>() : null;
                if (resumeTitleText != null && resumeTitleText.font != targetPaperFont)
                {
                    return true;
                }
            }

            return false;
        }

        private static void OnEditorSceneOpened(Scene scene, OpenSceneMode mode)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode ||
                EditorApplication.isCompiling ||
                EditorApplication.isUpdating)
            {
                return;
            }

            if (mode == OpenSceneMode.Single &&
                scene.IsValid() &&
                scene.path == WorkScenePath)
            {
                if (IsSeungjaeIntegratedSceneActive())
                {
                    return;
                }

                if (Object.FindAnyObjectByType<TimeEnvironmentController>() == null ||
                    (HasConvenienceStoreMapScene() &&
                     (GameObject.Find("ConvenienceStore_Map") == null ||
                      GameObject.Find("Counter_ManualCube") == null ||
                      GameObject.Find("Counter_PosMonitorRoot") == null ||
                      GameObject.Find("CounterMonitorScreenCanvas") == null ||
                      GameObject.Find("LobbyOverviewCamera") == null ||
                      GameObject.Find("PosSettlementStage") == null ||
                      GameObject.Find(VoiceIntegrationRootName) == null ||
                      Object.FindAnyObjectByType<EmployeeMovementController>() == null ||
                      Object.FindAnyObjectByType<StoreInventoryManager>() == null ||
                      (ConvenienceStoreProductPopulator.HasSellableAssetsImported() &&
                       ConvenienceStoreProductPopulator.NeedsProductShelfRefresh(GameObject.Find(ConvenienceStoreProductPopulator.PopulatedMarkerName))) ||
                      Object.FindAnyObjectByType<PlayerRigController>() == null)))
                {
                    BuildUiPrefabAndWorkScene();
                    return;
                }

                SyncAnimatedCustomerNpcSystemOnActiveScene();
                SyncUnifiedSharedCounterOnActiveScene();
                SyncAnimatedEmployeeSkeletonOnActiveScene();
                SyncPlayerAstronautAndWhisperOnActiveScene();
                SyncExteriorLobbyStageOnActiveScene();
            }
        }

        private static void EnsurePrefabTimerTextWidth(GameObject prefabAsset)
        {
            if (prefabAsset == null) return;
            Transform timerTransform = prefabAsset.transform.Find("InGameHud/TopStoreBar/TimerText");
            RectTransform timerRect = timerTransform != null ? timerTransform.GetComponent<RectTransform>() : null;
            if (timerRect != null && timerRect.sizeDelta.x < 420f)
            {
                timerRect.sizeDelta = new Vector2(460f, timerRect.sizeDelta.y);
                Text timerText = timerTransform.GetComponent<Text>();
                if (timerText != null)
                {
                    timerText.fontSize = 24;
                    timerText.text = "08:00 (낮)  ·  남은 02:00";
                }
                PrefabUtility.SavePrefabAsset(prefabAsset);
                AssetDatabase.SaveAssets();
            }
        }

        private static void SyncAudioClipsOnPrefabAndActiveScene(GameObject prefabAsset)
        {
            string[] audioFiles =
            {
                "BGM_Lobby.mp3",
                "BGM_Normal.mp3",
                "BGM_Crisis.mp3",
                "BGM_Settlement.mp3",
                "SFX_PencilWrite.mp3",
                "SFX_DayTitleTransition.mp3",
                "SFX_CheckoutClick.mp3",
                "SFX_CheckoutCoin.mp3"
            };
            for (int i = 0; i < audioFiles.Length; i++)
            {
                string fullPath = $"{AudioAssetDir}/{audioFiles[i]}";
                if (File.Exists(fullPath) && AssetDatabase.LoadAssetAtPath<AudioClip>(fullPath) == null)
                {
                    AssetDatabase.ImportAsset(fullPath, ImportAssetOptions.ForceSynchronousImport);
                }
            }

            StoreAudioManager prefabAudio = prefabAsset != null ? prefabAsset.GetComponent<StoreAudioManager>() : null;
            if (prefabAudio != null)
            {
                SerializedObject checkSo = new SerializedObject(prefabAudio);
                AudioClip lobbyClip = checkSo.FindProperty("_lobbyBgmClip")?.objectReferenceValue as AudioClip;
                AudioClip normalClip = checkSo.FindProperty("_dayNormalBgmClip")?.objectReferenceValue as AudioClip;
                AudioClip crisisClip = checkSo.FindProperty("_dayCrisisBgmClip")?.objectReferenceValue as AudioClip;
                AudioClip settleClip = checkSo.FindProperty("_settlementBgmClip")?.objectReferenceValue as AudioClip;
                AudioClip pencilClip = checkSo.FindProperty("_pencilWriteClip")?.objectReferenceValue as AudioClip;
                AudioClip dayTitleClip = checkSo.FindProperty("_dayTitleTransitionClip")?.objectReferenceValue as AudioClip;
                AudioClip checkoutClickClip = checkSo.FindProperty("_checkoutClickClip")?.objectReferenceValue as AudioClip;
                AudioClip checkoutCoinClip = checkSo.FindProperty("_checkoutCoinClip")?.objectReferenceValue as AudioClip;

                bool needsUpdate = lobbyClip == null || normalClip == null || crisisClip == null || settleClip == null ||
                                   pencilClip == null || dayTitleClip == null || checkoutClickClip == null || checkoutCoinClip == null ||
                                   lobbyClip == normalClip || crisisClip == normalClip || settleClip == normalClip;

                if (needsUpdate)
                {
                    AssignDefaultAudioClips(prefabAudio);
                    PrefabUtility.SavePrefabAsset(prefabAsset);

                    StoreAudioManager sceneAudio = Object.FindAnyObjectByType<StoreAudioManager>();
                    if (sceneAudio != null)
                    {
                        AssignDefaultAudioClips(sceneAudio);
                        EditorUtility.SetDirty(sceneAudio);
                        if (sceneAudio.gameObject.scene.IsValid())
                        {
                            EditorSceneManager.MarkSceneDirty(sceneAudio.gameObject.scene);
                            EditorSceneManager.SaveScene(sceneAudio.gameObject.scene);
                        }
                    }

                    AssetDatabase.SaveAssets();
                    Debug.Log("[OpenSourceTeam6.UI] 4종 BGM(로비/영업/분노/정산) 오디오 클립 자동 연결 완료!");
                }
            }

            StoreUiSessionController prefabSession = prefabAsset != null ? prefabAsset.GetComponent<StoreUiSessionController>() : null;
            GameObject worldUiPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(WorldUiPrefabPath);
            if (prefabSession != null && worldUiPrefab != null)
            {
                SerializedObject sessionSo = new SerializedObject(prefabSession);
                SerializedProperty worldPrefabProp = sessionSo.FindProperty("defaultWorldStatusPrefab");
                if (worldPrefabProp != null && worldPrefabProp.objectReferenceValue == null)
                {
                    worldPrefabProp.objectReferenceValue = worldUiPrefab;
                    sessionSo.ApplyModifiedPropertiesWithoutUndo();
                    PrefabUtility.SavePrefabAsset(prefabAsset);
                    AssetDatabase.SaveAssets();
                }
            }
        }

        private static void SyncBookAndReceiptModelsOnActiveScene()
        {
            Scene activeScene = SceneManager.GetActiveScene();
            if (!activeScene.IsValid() || activeScene.path != WorkScenePath) return;

            bool sceneModified = false;

            GameObject manualCube = GameObject.Find("Counter_ManualCube");
            if (manualCube != null && manualCube.transform.Find("Counter_ManualBookModel") == null)
            {
                GameObject bookPrefab = LoadPrefabByPathOrGuid(CounterManualBookPrefabPath, CounterManualBookPrefabGuid)
                                        ?? LoadPrefabByPathOrGuid(CounterManualBookFallbackPrefabPath, CounterManualBookFallbackPrefabGuid);
                if (bookPrefab != null)
                {
                    ConfigureCounterManualBookVisual(manualCube);
                    sceneModified = true;
                }
            }

            PosSettlementStageController posStage = Object.FindAnyObjectByType<PosSettlementStageController>(FindObjectsInactive.Include);
            if (posStage != null)
            {
                Transform receiptPivot = posStage.transform.Find("PosStageVisualRoot/PosMachinePivot/PosReceiptPaperPivot");
                if (receiptPivot != null)
                {
                    if (Vector3.Distance(receiptPivot.localPosition, new Vector3(0.098f, 0.20f, 0.03f)) > 0.01f &&
                        posStage.transform.Find("PosStageVisualRoot/PosMachinePivot/Register_Model") != null)
                    {
                        receiptPivot.localPosition = new Vector3(0.098f, 0.20f, 0.03f);
                        Material whiteMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/_Project/LeeSeungJae/Assets/ConvenienceStoreMaterials/White.mat");
                        Material darkMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/_Project/LeeSeungJae/Assets/ConvenienceStoreMaterials/Dark.mat");
                        ConfigurePosReceiptPageVisual(receiptPivot.gameObject, whiteMat, darkMat);
                        sceneModified = true;
                    }
                    else if (receiptPivot.Find("PosReceiptBookPageModel") == null)
                    {
                        GameObject pagePrefab = LoadPrefabByPathOrGuid(PosReceiptPagePrefabPath, PosReceiptPagePrefabGuid);
                        if (pagePrefab != null)
                        {
                            Material whiteMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/_Project/LeeSeungJae/Assets/ConvenienceStoreMaterials/White.mat");
                            Material darkMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/_Project/LeeSeungJae/Assets/ConvenienceStoreMaterials/Dark.mat");
                            ConfigurePosReceiptPageVisual(receiptPivot.gameObject, whiteMat, darkMat);
                            sceneModified = true;
                        }
                    }
                }
            }

            if (sceneModified)
            {
                EditorSceneManager.MarkSceneDirty(activeScene);
                EditorSceneManager.SaveScene(activeScene);
                AssetDatabase.SaveAssets();
                Debug.Log("[OpenSourceTeam6.UI] BooksEssentials 에셋(계산대 설명서 오픈북 + 정산 씬 영수증 출력 페이지) 씬 동기화 완료!");
            }
        }

        private static void ConfigureCounterManualBookVisual(GameObject manualCube)
        {
            if (manualCube == null) return;

            GameObject bookPrefab = LoadPrefabByPathOrGuid(CounterManualBookPrefabPath, CounterManualBookPrefabGuid)
                                    ?? LoadPrefabByPathOrGuid(CounterManualBookFallbackPrefabPath, CounterManualBookFallbackPrefabGuid);

            if (bookPrefab != null)
            {
                // 기존 큐브 렌더러 및 책등 자식 제거
                MeshRenderer rootRenderer = manualCube.GetComponent<MeshRenderer>();
                if (rootRenderer != null) Object.DestroyImmediate(rootRenderer);
                MeshFilter rootFilter = manualCube.GetComponent<MeshFilter>();
                if (rootFilter != null) Object.DestroyImmediate(rootFilter);

                Transform oldSpine = manualCube.transform.Find("ManualSpineAccent");
                if (oldSpine != null) Object.DestroyImmediate(oldSpine.gameObject);
                Transform oldBook = manualCube.transform.Find("Counter_ManualBookModel");
                if (oldBook != null) Object.DestroyImmediate(oldBook.gameObject);

                manualCube.transform.position = UnifiedManualPos;
                manualCube.transform.localScale = Vector3.one;
                manualCube.transform.localEulerAngles = UnifiedManualEuler;

                BoxCollider boxCol = manualCube.GetComponent<BoxCollider>();
                if (boxCol == null) boxCol = manualCube.AddComponent<BoxCollider>();
                boxCol.center = new Vector3(0f, 0.035f, 0f);
                boxCol.size = new Vector3(0.34f, 0.085f, 0.24f);

                GameObject bookModel = (GameObject)PrefabUtility.InstantiatePrefab(bookPrefab, manualCube.transform);
                bookModel.name = "Counter_ManualBookModel";
                Collider[] childCols = bookModel.GetComponentsInChildren<Collider>(true);
                for (int i = 0; i < childCols.Length; i++)
                {
                    if (childCols[i] != null) Object.DestroyImmediate(childCols[i]);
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

                ApplyBookUrpColors(bookModel, isReceiptPage: false);

                Renderer bookRenderer = bookModel.GetComponentInChildren<Renderer>();
                if (bookRenderer != null)
                {
                    float liftY = manualCube.transform.position.y - bookRenderer.bounds.min.y;
                    bookModel.transform.position += new Vector3(0f, liftY, 0f);
                }

                return;
            }

            // 폴백: 에셋이 없을 경우 기존 큐브 형태 생성
            if (manualCube.GetComponent<MeshFilter>() == null)
            {
                GameObject fallbackCube = GameObject.CreatePrimitive(PrimitiveType.Cube);
                Mesh fallbackMesh = fallbackCube.GetComponent<MeshFilter>().sharedMesh;
                Object.DestroyImmediate(fallbackCube);
                manualCube.AddComponent<MeshFilter>().sharedMesh = fallbackMesh;
                MeshRenderer mr = manualCube.AddComponent<MeshRenderer>();
                Material coverMat = AssetDatabase.LoadAssetAtPath<Material>(ManualCubeMatPath);
                if (coverMat != null) mr.sharedMaterial = coverMat;
            }
            manualCube.transform.position = new Vector3(UnifiedManualPos.x, 1.11f, UnifiedManualPos.z);
            manualCube.transform.localScale = new Vector3(0.28f, 0.14f, 0.22f);
        }

        private static void ConfigurePosReceiptPageVisual(
            GameObject receiptPivot,
            Material whiteMat,
            Material darkMat)
        {
            if (receiptPivot == null) return;

            for (int i = receiptPivot.transform.childCount - 1; i >= 0; i--)
            {
                Object.DestroyImmediate(receiptPivot.transform.GetChild(i).gameObject);
            }

            GameObject pagePrefab = LoadPrefabByPathOrGuid(PosReceiptPagePrefabPath, PosReceiptPagePrefabGuid);
            if (pagePrefab != null)
            {
                GameObject pageModel = (GameObject)PrefabUtility.InstantiatePrefab(pagePrefab, receiptPivot.transform);
                pageModel.name = "PosReceiptBookPageModel";
                Collider[] cols = pageModel.GetComponentsInChildren<Collider>(true);
                for (int i = 0; i < cols.Length; i++)
                {
                    if (cols[i] != null) Object.DestroyImmediate(cols[i]);
                }

                MeshFilter mf = pageModel.GetComponentInChildren<MeshFilter>();
                Mesh mesh = mf != null ? mf.sharedMesh : null;
                Bounds mb = mesh != null ? mesh.bounds : new Bounds(Vector3.zero, new Vector3(2.55f, 3.98f, 0.044f));
                float sx = 0.145f / Mathf.Max(0.001f, mb.size.x);
                float sy = 1.00f / Mathf.Max(0.001f, mb.size.y);
                float sz = sx;
                float zSign = GetOpenPagesLocalZSign(mesh);

                pageModel.transform.localRotation = zSign >= 0f
                    ? Quaternion.identity
                    : Quaternion.Euler(0f, 180f, 0f);
                pageModel.transform.localScale = new Vector3(sx, sy, sz);
                pageModel.transform.localPosition = new Vector3(
                    -mb.center.x * sx,
                    0.5f - mb.center.y * sy,
                    -mb.center.z * sz);

                ApplyBookUrpColors(pageModel, isReceiptPage: true);
                return;
            }

            // 폴백: 에셋이 없을 경우 기존 큐브 영수증 생성
            GameObject paperMesh = GameObject.CreatePrimitive(PrimitiveType.Cube);
            paperMesh.name = "PosReceiptPaperMesh";
            paperMesh.transform.SetParent(receiptPivot.transform, false);
            paperMesh.transform.localPosition = new Vector3(0f, 0.5f, 0f);
            paperMesh.transform.localScale = new Vector3(0.16f, 1.0f, 0.008f);
            Collider paperCol = paperMesh.GetComponent<Collider>();
            if (paperCol != null) Object.DestroyImmediate(paperCol);
            if (whiteMat != null) paperMesh.GetComponent<Renderer>().sharedMaterial = whiteMat;

            for (int line = 0; line < 4; line++)
            {
                GameObject inkLine = GameObject.CreatePrimitive(PrimitiveType.Cube);
                inkLine.name = $"ReceiptInkLine_{line + 1}";
                inkLine.transform.SetParent(receiptPivot.transform, false);
                inkLine.transform.localPosition = new Vector3(0f, 0.22f + line * 0.18f, 0.006f);
                inkLine.transform.localScale = new Vector3(0.11f, 0.032f, 0.004f);
                Collider lc = inkLine.GetComponent<Collider>();
                if (lc != null) Object.DestroyImmediate(lc);
                if (darkMat != null) inkLine.GetComponent<Renderer>().sharedMaterial = darkMat;
            }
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
                if (vi >= 0 && vi < verts.Length)
                {
                    sumZ += verts[vi].z;
                }
            }

            float avgZ = sumZ / tris.Length;
            return (avgZ - mesh.bounds.center.z) >= 0f ? 1f : -1f;
        }

        private static void ApplyBookUrpColors(GameObject instance, bool isReceiptPage)
        {
            if (instance == null) return;
            ConvenienceStoreProductPopulator.EnsureUrpMaterialsOnRenderers(instance);

            Renderer[] renderers = instance.GetComponentsInChildren<Renderer>(true);
            for (int r = 0; r < renderers.Length; r++)
            {
                Material[] mats = renderers[r].sharedMaterials;
                if (mats == null) continue;

                for (int m = 0; m < mats.Length; m++)
                {
                    Material mat = mats[m];
                    if (mat == null) continue;

                    string matName = mat.name ?? string.Empty;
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
                        targetColor = isReceiptPage
                            ? new Color(0.96f, 0.95f, 0.90f, 1f)
                            : new Color(0.95f, 0.91f, 0.82f, 1f);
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

                    if (mat.HasProperty("_BaseColor"))
                    {
                        mat.SetColor("_BaseColor", targetColor);
                    }
                    if (mat.HasProperty("_Color"))
                    {
                        mat.SetColor("_Color", targetColor);
                    }
                    if (mat.HasProperty("_Smoothness"))
                    {
                        mat.SetFloat("_Smoothness", smoothness);
                    }
                    EditorUtility.SetDirty(mat);
                }
            }
        }

        [MenuItem(ApplyFontMenuPath, priority = 205)]
        public static void ApplyCustomFontAndTransparentLobbyMenu()
        {
            BuildUiPrefabAndWorkScene();
        }

        [MenuItem(MenuPath, priority = 200)]
        public static void BuildUiPrefabAndWorkScene()
        {
            EnsureFolders();
            Sprite fillSprite = EnsureWhiteSprite();
            Sprite portraitSprite = EnsurePortraitSilhouetteSprite();
            EnsureKenneyUiSprites();
            Font koreanFont = ResolvePrimaryUiFont();
            Font englishAccentFont = ResolveEnglishAccentFont(koreanFont);
            Font paperHandwritingFont = ResolvePaperHandwritingFont(koreanFont);

            GameObject tempWorldUi = BuildWorldStatusHierarchy(koreanFont, fillSprite);
            GameObject savedWorldUiPrefab = PrefabUtility.SaveAsPrefabAsset(tempWorldUi, WorldUiPrefabPath);
            Object.DestroyImmediate(tempWorldUi);

            GameObject tempRoot = BuildStoreUiHierarchy(koreanFont, englishAccentFont, paperHandwritingFont, fillSprite, portraitSprite, savedWorldUiPrefab);
            GameObject savedPrefab = PrefabUtility.SaveAsPrefabAsset(tempRoot, PrefabPath);
            Object.DestroyImmediate(tempRoot);

            BuildWorkScene(savedPrefab, savedWorldUiPrefab, koreanFont, paperHandwritingFont != null ? paperHandwritingFont : koreanFont, fillSprite);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            Debug.Log($"[OpenSourceTeam6.UI] 데모 규격 반영 UI 프리팹 및 검증 씬 생성 완료 (기본 UI 폰트: {(koreanFont != null ? koreanFont.name : "Default")}, 영문 포인트: {(englishAccentFont != null ? englishAccentFont.name : "Default")}, 종이 손글씨: {(paperHandwritingFont != null ? paperHandwritingFont.name : "Default")}): {PrefabPath}, {WorldUiPrefabPath}, {WorkScenePath}");
        }

        /// <summary>
        /// 이력서, 메모장, 인수인계 수첩 등 종이 위에 적히는 텍스트에 공통으로 적용하는 손글씨 폰트(KyoboHandwriting2025lyb)를 로드한다.
        /// </summary>
        public static Font ResolvePaperHandwritingFont(Font fallbackFont = null)
        {
            string selectedPath = null;
            if (File.Exists(PaperHandwritingFontPath))
            {
                selectedPath = PaperHandwritingFontPath;
            }
            else if (Directory.Exists(FontAssetDir))
            {
                string[] candidates = Directory.GetFiles(FontAssetDir, "*.ttf");
                for (int i = 0; i < candidates.Length; i++)
                {
                    string normalized = candidates[i].Replace('\\', '/');
                    if (normalized.IndexOf("Kyobo", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        normalized.IndexOf("Handwriting", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        selectedPath = normalized;
                        break;
                    }
                }
            }

            if (!string.IsNullOrEmpty(selectedPath))
            {
                if (AssetDatabase.LoadAssetAtPath<Font>(selectedPath) == null)
                {
                    AssetDatabase.ImportAsset(selectedPath, ImportAssetOptions.ForceSynchronousImport);
                }

                TrueTypeFontImporter paperImporter = AssetImporter.GetAtPath(selectedPath) as TrueTypeFontImporter;
                if (paperImporter != null)
                {
                    Font[] desiredReferences = fallbackFont != null
                        ? new[] { fallbackFont }
                        : Array.Empty<Font>();

                    string[] desiredNames = BuildUniqueFontNames(
                        paperImporter.fontTTFName,
                        "KyoboHandwriting2025lyb",
                        "Malgun Gothic",
                        "맑은 고딕",
                        "Arial");

                    bool needsReimport =
                        paperImporter.fontTextureCase != FontTextureCase.Dynamic ||
                        !paperImporter.includeFontData ||
                        !AreStringArraysEqual(paperImporter.fontNames, desiredNames) ||
                        !AreFontArraysEqual(paperImporter.fontReferences, desiredReferences);

                    if (needsReimport)
                    {
                        paperImporter.fontTextureCase = FontTextureCase.Dynamic;
                        paperImporter.includeFontData = true;
                        ApplyFontImporterFallbackSettings(paperImporter, desiredNames, desiredReferences);
                        paperImporter.SaveAndReimport();
                    }
                }

                Font paperFont = AssetDatabase.LoadAssetAtPath<Font>(selectedPath);
                if (paperFont != null)
                {
                    return paperFont;
                }
            }

            return fallbackFont != null
                ? fallbackFont
                : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        }

        private static Font ResolveKoreanFallbackFont(out string koreanFontName)
        {
            koreanFontName = "BusanDandiMyeongjo";
            string selectedPath = null;
            if (File.Exists(KoreanFallbackFontPath))
            {
                selectedPath = KoreanFallbackFontPath;
            }
            else if (Directory.Exists(FontAssetDir))
            {
                string[] candidates = Directory.GetFiles(FontAssetDir, "*.ttf");
                for (int i = 0; i < candidates.Length; i++)
                {
                    string normalized = candidates[i].Replace('\\', '/');
                    if (normalized.IndexOf("BusanDandi", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        normalized.IndexOf("부산단디", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        selectedPath = normalized;
                        break;
                    }
                }
            }

            if (string.IsNullOrEmpty(selectedPath))
            {
                return null;
            }

            if (AssetDatabase.LoadAssetAtPath<Font>(selectedPath) == null)
            {
                AssetDatabase.ImportAsset(selectedPath, ImportAssetOptions.ForceSynchronousImport);
            }

            TrueTypeFontImporter koreanImporter = AssetImporter.GetAtPath(selectedPath) as TrueTypeFontImporter;
            if (koreanImporter != null)
            {
                if (!string.IsNullOrWhiteSpace(koreanImporter.fontTTFName))
                {
                    koreanFontName = koreanImporter.fontTTFName;
                }

                string[] desiredKoreanNames = BuildUniqueFontNames(
                    koreanImporter.fontTTFName,
                    "BusanDandiMyeongjo",
                    "부산단디명조",
                    "Malgun Gothic",
                    "맑은 고딕",
                    "Arial");

                bool needsReimport =
                    koreanImporter.fontTextureCase != FontTextureCase.Dynamic ||
                    !koreanImporter.includeFontData ||
                    !AreStringArraysEqual(koreanImporter.fontNames, desiredKoreanNames);

                if (needsReimport)
                {
                    koreanImporter.fontTextureCase = FontTextureCase.Dynamic;
                    koreanImporter.includeFontData = true;
                    ApplyFontImporterFallbackSettings(koreanImporter, desiredKoreanNames, Array.Empty<Font>());
                    koreanImporter.SaveAndReimport();
                }
            }

            return AssetDatabase.LoadAssetAtPath<Font>(selectedPath);
        }

        private static Font ResolvePrimaryUiFont()
        {
            Font koreanFont = ResolveKoreanFallbackFont(out string koreanTtfName);
            ResolveEnglishAccentFont(koreanFont, koreanTtfName);

            if (koreanFont != null)
            {
                return koreanFont;
            }

            if (File.Exists(PrimaryFontPath))
            {
                Font fallbackEnglish = AssetDatabase.LoadAssetAtPath<Font>(PrimaryFontPath);
                if (fallbackEnglish != null)
                {
                    return fallbackEnglish;
                }
            }

            return Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        }

        private static Font ResolveEnglishAccentFont(Font koreanFallbackFont, string koreanTtfName = "BusanDandiMyeongjo")
        {
            string selectedPath = File.Exists(PrimaryFontPath) ? PrimaryFontPath : null;
            if (!string.IsNullOrEmpty(selectedPath))
            {
                if (AssetDatabase.LoadAssetAtPath<Font>(selectedPath) == null)
                {
                    AssetDatabase.ImportAsset(selectedPath, ImportAssetOptions.ForceSynchronousImport);
                }

                TrueTypeFontImporter fontImporter = AssetImporter.GetAtPath(selectedPath) as TrueTypeFontImporter;
                if (fontImporter != null)
                {
                    Font[] desiredReferences = koreanFallbackFont != null
                        ? new[] { koreanFallbackFont }
                        : Array.Empty<Font>();

                    string[] desiredFontNames = BuildUniqueFontNames(
                        fontImporter.fontTTFName,
                        "Cafe24 Behappy",
                        koreanTtfName,
                        "BusanDandiMyeongjo",
                        "부산단디명조",
                        "Malgun Gothic",
                        "맑은 고딕",
                        "AppleGothic",
                        "Arial");

                    bool needsReimport =
                        fontImporter.fontTextureCase != FontTextureCase.Dynamic ||
                        !fontImporter.includeFontData ||
                        !AreStringArraysEqual(fontImporter.fontNames, desiredFontNames) ||
                        !AreFontArraysEqual(fontImporter.fontReferences, desiredReferences);

                    if (needsReimport)
                    {
                        fontImporter.fontTextureCase = FontTextureCase.Dynamic;
                        fontImporter.includeFontData = true;
                        ApplyFontImporterFallbackSettings(fontImporter, desiredFontNames, desiredReferences);
                        fontImporter.SaveAndReimport();
                    }
                }

                Font englishFont = AssetDatabase.LoadAssetAtPath<Font>(selectedPath);
                if (englishFont != null)
                {
                    return englishFont;
                }
            }

            return koreanFallbackFont != null
                ? koreanFallbackFont
                : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        }

        private static void ApplyFontImporterFallbackSettings(
            TrueTypeFontImporter importer,
            string[] fontNames,
            Font[] fallbackReferences)
        {
            SerializedObject so = new SerializedObject(importer);
            SerializedProperty namesProp = so.FindProperty("m_FontNames");
            if (namesProp != null && fontNames != null)
            {
                namesProp.arraySize = fontNames.Length;
                for (int i = 0; i < fontNames.Length; i++)
                {
                    namesProp.GetArrayElementAtIndex(i).stringValue = fontNames[i];
                }
            }

            SerializedProperty refsProp = so.FindProperty("m_FallbackFontReferences");
            if (refsProp != null && fallbackReferences != null)
            {
                refsProp.arraySize = fallbackReferences.Length;
                for (int i = 0; i < fallbackReferences.Length; i++)
                {
                    refsProp.GetArrayElementAtIndex(i).objectReferenceValue = fallbackReferences[i];
                }
            }

            so.ApplyModifiedPropertiesWithoutUndo();
        }

        private static string[] BuildUniqueFontNames(params string[] names)
        {
            List<string> result = new List<string>(names.Length);
            for (int i = 0; i < names.Length; i++)
            {
                string candidate = names[i];
                if (string.IsNullOrWhiteSpace(candidate)) continue;
                bool exists = false;
                for (int j = 0; j < result.Count; j++)
                {
                    if (string.Equals(result[j], candidate, StringComparison.Ordinal))
                    {
                        exists = true;
                        break;
                    }
                }
                if (!exists)
                {
                    result.Add(candidate);
                }
            }
            return result.ToArray();
        }

        private static bool AreStringArraysEqual(string[] a, string[] b)
        {
            if (a == null && b == null) return true;
            if (a == null || b == null || a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++)
            {
                if (!string.Equals(a[i], b[i], StringComparison.Ordinal))
                {
                    return false;
                }
            }
            return true;
        }

        private static bool AreFontArraysEqual(Font[] a, Font[] b)
        {
            if (a == null && b == null) return true;
            if (a == null || b == null || a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++)
            {
                if (a[i] != b[i])
                {
                    return false;
                }
            }
            return true;
        }

        private static void EnsureFolders()
        {
            if (!AssetDatabase.IsValidFolder("Assets/_Project/SongJaeMyeong/Assets"))
                AssetDatabase.CreateFolder("Assets/_Project/SongJaeMyeong", "Assets");
            if (!AssetDatabase.IsValidFolder(UiAssetDir))
                AssetDatabase.CreateFolder("Assets/_Project/SongJaeMyeong/Assets", "UI");
            if (!AssetDatabase.IsValidFolder(FontAssetDir))
                AssetDatabase.CreateFolder("Assets/_Project/SongJaeMyeong/Assets", "Fonts");
            if (!AssetDatabase.IsValidFolder("Assets/_Project/SongJaeMyeong/Prefabs"))
                AssetDatabase.CreateFolder("Assets/_Project/SongJaeMyeong", "Prefabs");
            if (!AssetDatabase.IsValidFolder("Assets/_Project/SongJaeMyeong/Scenes"))
                AssetDatabase.CreateFolder("Assets/_Project/SongJaeMyeong", "Scenes");
        }

        private static Sprite EnsureWhiteSprite()
        {
            if (!File.Exists(WhiteSpritePath))
            {
                Texture2D tex = new Texture2D(4, 4, TextureFormat.RGBA32, false);
                Color[] pixels = new Color[16];
                for (int i = 0; i < pixels.Length; i++) pixels[i] = Color.white;
                tex.SetPixels(pixels);
                tex.Apply();
                byte[] png = tex.EncodeToPNG();
                Object.DestroyImmediate(tex);
                File.WriteAllBytes(WhiteSpritePath, png);
                AssetDatabase.ImportAsset(WhiteSpritePath, ImportAssetOptions.ForceSynchronousImport);
            }

            TextureImporter importer = AssetImporter.GetAtPath(WhiteSpritePath) as TextureImporter;
            if (importer != null && importer.textureType != TextureImporterType.Sprite)
            {
                importer.textureType = TextureImporterType.Sprite;
                importer.spriteImportMode = SpriteImportMode.Single;
                importer.mipmapEnabled = false;
                importer.filterMode = FilterMode.Bilinear;
                importer.SaveAndReimport();
            }

            return AssetDatabase.LoadAssetAtPath<Sprite>(WhiteSpritePath);
        }

        private static Sprite EnsurePortraitSilhouetteSprite()
        {
            if (!File.Exists(PortraitSpritePath))
            {
                const int size = 256;
                Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
                Color bg = new Color(0.12f, 0.16f, 0.22f, 1f);
                Color silhouette = new Color(0.56f, 0.60f, 0.66f, 1f);

                for (int y = 0; y < size; y++)
                {
                    for (int x = 0; x < size; x++)
                    {
                        float nx = (x - size * 0.5f) / (size * 0.5f);
                        float ny = (y - size * 0.5f) / (size * 0.5f);

                        // Head ellipse (upper center)
                        float headDx = nx / 0.29f;
                        float headDy = (ny - 0.18f) / 0.34f;
                        bool inHead = (headDx * headDx + headDy * headDy) <= 1.0f;

                        // Ears
                        float earDx = (Mathf.Abs(nx) - 0.27f) / 0.055f;
                        float earDy = (ny - 0.15f) / 0.09f;
                        bool inEars = (earDx * earDx + earDy * earDy) <= 1.0f;

                        // Neck
                        bool inNeck = Mathf.Abs(nx) <= 0.12f && ny >= -0.30f && ny <= -0.08f;

                        // Shoulders & upper torso bust
                        float shoulderDx = nx / 0.68f;
                        float shoulderDy = (ny + 0.82f) / 0.62f;
                        bool inShoulders = ny <= -0.20f && (shoulderDx * shoulderDx + shoulderDy * shoulderDy) <= 1.0f;

                        tex.SetPixel(x, y, (inHead || inEars || inNeck || inShoulders) ? silhouette : bg);
                    }
                }

                tex.Apply();
                byte[] png = tex.EncodeToPNG();
                Object.DestroyImmediate(tex);
                File.WriteAllBytes(PortraitSpritePath, png);
                AssetDatabase.ImportAsset(PortraitSpritePath, ImportAssetOptions.ForceSynchronousImport);
            }

            TextureImporter importer = AssetImporter.GetAtPath(PortraitSpritePath) as TextureImporter;
            if (importer != null && importer.textureType != TextureImporterType.Sprite)
            {
                importer.textureType = TextureImporterType.Sprite;
                importer.spriteImportMode = SpriteImportMode.Single;
                importer.mipmapEnabled = false;
                importer.filterMode = FilterMode.Bilinear;
                importer.SaveAndReimport();
            }

            return AssetDatabase.LoadAssetAtPath<Sprite>(PortraitSpritePath);
        }

        private static Sprite EnsureSmoothRectSprite()
        {
            if (!File.Exists(SmoothRectSpritePath))
            {
                const int size = 32;
                Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
                for (int y = 0; y < size; y++)
                {
                    int dy = Mathf.Min(y, size - 1 - y);
                    for (int x = 0; x < size; x++)
                    {
                        int dx = Mathf.Min(x, size - 1 - x);
                        int edgeDist = Mathf.Min(dx, dy);
                        float alpha;
                        if (edgeDist == 0)
                        {
                            alpha = 0f;
                        }
                        else if (edgeDist == 1)
                        {
                            alpha = (dx == 1 && dy == 1) ? 0.32f : 0.55f;
                        }
                        else
                        {
                            alpha = 1f;
                        }

                        tex.SetPixel(x, y, new Color(1f, 1f, 1f, alpha));
                    }
                }

                tex.Apply();
                byte[] png = tex.EncodeToPNG();
                Object.DestroyImmediate(tex);
                File.WriteAllBytes(SmoothRectSpritePath, png);
                AssetDatabase.ImportAsset(SmoothRectSpritePath, ImportAssetOptions.ForceSynchronousImport);
            }

            return ConfigureUiSpriteAsset(
                SmoothRectSpritePath,
                new Vector4(4f, 4f, 4f, 4f),
                maxTextureSize: 64,
                enableMipmaps: true,
                uncompressed: true,
                filterMode: FilterMode.Trilinear,
                anisoLevel: 4);
        }

        private static void EnsureKenneyUiSprites()
        {
            _panelCardSprite = ConfigureUiSpriteAsset(PanelCardSpritePath, new Vector4(24f, 24f, 24f, 24f));
            _buttonDepthSprite = ConfigureUiSpriteAsset(ButtonDepthSpritePath, new Vector4(24f, 30f, 24f, 24f));
            _inputBoxSprite = ConfigureUiSpriteAsset(InputBoxSpritePath, new Vector4(24f, 24f, 24f, 24f));
            _barTrackSprite = ConfigureUiSpriteAsset(BarTrackSpritePath, new Vector4(20f, 20f, 20f, 20f));
            _sliderHandleSprite = ConfigureUiSpriteAsset(SliderHandleSpritePath, Vector4.zero);
            _resumeClipboardSprite = ConfigureUiSpriteAsset(ResumeClipboardSpritePath, Vector4.zero, maxTextureSize: 2048);
            _postItNoteSprite = ConfigureUiSpriteAsset(
                PostItSpritePath,
                Vector4.zero,
                maxTextureSize: 1024,
                enableMipmaps: true,
                uncompressed: true,
                filterMode: FilterMode.Trilinear,
                anisoLevel: 8);
            ConfigureUiSpriteAsset(
                StoreMapBlueprintSpritePath,
                Vector4.zero,
                maxTextureSize: 2048,
                enableMipmaps: true,
                uncompressed: true,
                filterMode: FilterMode.Trilinear,
                anisoLevel: 8);
            ConfigureUiSpriteAsset(
                ResourcesMapBlueprintSpritePath,
                Vector4.zero,
                maxTextureSize: 2048,
                enableMipmaps: true,
                uncompressed: true,
                filterMode: FilterMode.Trilinear,
                anisoLevel: 8);
            ConfigureUiSpriteAsset(
                MapFoldedIconSpritePath,
                Vector4.zero,
                maxTextureSize: 1024,
                enableMipmaps: true,
                uncompressed: true,
                filterMode: FilterMode.Trilinear,
                anisoLevel: 8);
            ConfigureUiSpriteAsset(
                ResourcesMapFoldedIconSpritePath,
                Vector4.zero,
                maxTextureSize: 1024,
                enableMipmaps: true,
                uncompressed: true,
                filterMode: FilterMode.Trilinear,
                anisoLevel: 8);
            _smoothRectSprite = EnsureSmoothRectSprite();
        }

        private static Sprite ConfigureUiSpriteAsset(
            string assetPath,
            Vector4 border,
            int maxTextureSize = 0,
            bool enableMipmaps = false,
            bool uncompressed = false,
            FilterMode filterMode = FilterMode.Bilinear,
            int anisoLevel = 1)
        {
            if (!File.Exists(assetPath))
            {
                return null;
            }

            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceSynchronousImport);
            TextureImporter importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            if (importer != null)
            {
                TextureImporterCompression targetCompression = uncompressed
                    ? TextureImporterCompression.Uncompressed
                    : TextureImporterCompression.Compressed;

                bool needsReimport =
                    importer.textureType != TextureImporterType.Sprite ||
                    importer.spriteImportMode != SpriteImportMode.Single ||
                    importer.spriteBorder != border ||
                    importer.mipmapEnabled != enableMipmaps ||
                    importer.filterMode != filterMode ||
                    importer.wrapMode != TextureWrapMode.Clamp ||
                    (uncompressed && importer.textureCompression != targetCompression) ||
                    (enableMipmaps && importer.anisoLevel != anisoLevel) ||
                    (maxTextureSize > 0 && importer.maxTextureSize < maxTextureSize);

                if (needsReimport)
                {
                    importer.textureType = TextureImporterType.Sprite;
                    importer.spriteImportMode = SpriteImportMode.Single;
                    importer.spriteBorder = border;
                    importer.mipmapEnabled = enableMipmaps;
                    importer.alphaIsTransparency = true;
                    importer.filterMode = filterMode;
                    importer.wrapMode = TextureWrapMode.Clamp;
                    importer.anisoLevel = anisoLevel;
                    if (uncompressed)
                    {
                        importer.textureCompression = targetCompression;
                    }
                    if (maxTextureSize > 0)
                    {
                        importer.maxTextureSize = maxTextureSize;
                    }
                    importer.SaveAndReimport();
                }
            }

            return AssetDatabase.LoadAssetAtPath<Sprite>(assetPath);
        }

        private static GameObject BuildStoreUiHierarchy(
            Font font,
            Font englishAccentFont,
            Font paperHandwritingFont,
            Sprite whiteSprite,
            Sprite portraitSprite,
            GameObject worldUiPrefab)
        {
            GameObject root = new GameObject("PF_StoreUIRoot");
            Canvas canvas = root.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 50;

            CanvasScaler scaler = root.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;

            root.AddComponent<GraphicRaycaster>();

            StandaloneCursorLockGate fallbackGate = root.AddComponent<StandaloneCursorLockGate>();
            StoreAudioManager audioManager = root.AddComponent<StoreAudioManager>();
            AssignDefaultAudioClips(audioManager);
            StoreUiSessionController sessionController = root.AddComponent<StoreUiSessionController>();

            Font resolvedPaperFont = paperHandwritingFont != null ? paperHandwritingFont : font;
            Sprite smoothRectSprite = _smoothRectSprite != null ? _smoothRectSprite : whiteSprite;
            LobbyPanelPresenter lobbyPresenter = BuildLobbyPanel(root.transform, font, englishAccentFont, whiteSprite, portraitSprite);
            PersonaSetupPanelPresenter personaSetupPresenter = BuildPersonaSetupPanel(root.transform, resolvedPaperFont, englishAccentFont, whiteSprite, portraitSprite);
            InGameHudPresenter hudPresenter = BuildInGameHud(root.transform, font, resolvedPaperFont, whiteSprite, smoothRectSprite);
            CommandOverlayPresenter overlayPresenter = BuildCommandOverlay(root.transform, font, whiteSprite);
            SettlementPanelPresenter settlementPresenter = BuildSettlementPanel(root.transform, font, resolvedPaperFont, whiteSprite);
            EmployeeSettlementPanelPresenter empSettlementPresenter = BuildEmployeeSettlementPanel(root.transform, resolvedPaperFont);
            EndingPanelPresenter endingPresenter = BuildEndingPanel(root.transform, font, whiteSprite);
            PausePanelPresenter pausePresenter = BuildPausePanel(root.transform, font, whiteSprite);
            SettingsPanelPresenter settingsPresenter = BuildSettingsPanel(root.transform, font, whiteSprite);

            personaSetupPresenter.SetVisible(false);
            hudPresenter.SetVisible(false);
            overlayPresenter.SetOpen(false);
            settlementPresenter.SetVisible(false);
            empSettlementPresenter.SetVisible(false);
            endingPresenter.SetVisible(false);
            pausePresenter.SetOpen(false);
            settingsPresenter.SetOpen(false);
            lobbyPresenter.SetVisible(true);

            SerializedObject so = new SerializedObject(sessionController);
            so.FindProperty("lobbyPanel").objectReferenceValue = lobbyPresenter;
            so.FindProperty("personaSetupPanel").objectReferenceValue = personaSetupPresenter;
            so.FindProperty("inGameHud").objectReferenceValue = hudPresenter;
            so.FindProperty("commandOverlay").objectReferenceValue = overlayPresenter;
            so.FindProperty("settlementPanel").objectReferenceValue = settlementPresenter;
            if (so.FindProperty("employeeSettlementPanel") != null)
            {
                so.FindProperty("employeeSettlementPanel").objectReferenceValue = empSettlementPresenter;
            }
            so.FindProperty("endingPanel").objectReferenceValue = endingPresenter;
            so.FindProperty("pausePanel").objectReferenceValue = pausePresenter;
            so.FindProperty("settingsPanel").objectReferenceValue = settingsPresenter;
            so.FindProperty("defaultWorldStatusPrefab").objectReferenceValue = worldUiPrefab;
            so.FindProperty("audioManager").objectReferenceValue = audioManager;
            so.FindProperty("standaloneFallbackGate").objectReferenceValue = fallbackGate;
            so.ApplyModifiedPropertiesWithoutUndo();

            return root;
        }

        private static EmployeeSettlementPanelPresenter BuildEmployeeSettlementPanel(Transform parent, Font paperFont)
        {
            GameObject panelObj = new GameObject("EmployeeSettlementPanel", typeof(RectTransform), typeof(Image));
            panelObj.transform.SetParent(parent, false);
            EmployeeSettlementPanelPresenter presenter = panelObj.AddComponent<EmployeeSettlementPanelPresenter>();
            presenter.EnsureRuntimeUiBuilt(paperFont, _resumeClipboardSprite);
            return presenter;
        }

        private static void AssignDefaultAudioClips(StoreAudioManager audioManager)
        {
            if (audioManager == null) return;

            SerializedObject audioSo = new SerializedObject(audioManager);
            SerializedProperty bgmVolProp = audioSo.FindProperty("_initialBgmVolume");
            if (bgmVolProp != null) bgmVolProp.floatValue = 0.30f;
            SerializedProperty inGameScaleProp = audioSo.FindProperty("_inGameBgmVolumeScale");
            if (inGameScaleProp != null) inGameScaleProp.floatValue = 0.55f;
            if (!TryBindClip(audioSo, "_lobbyBgmClip", "BGM_Lobby"))
            {
                TryBindClip(audioSo, "_lobbyBgmClip", "BGM_Normal");
            }

            if (!TryBindClip(audioSo, "_dayNormalBgmClip", "BGM_Normal"))
            {
                TryBindClip(audioSo, "_dayNormalBgmClip", "BGM_Lobby");
            }

            if (!TryBindClip(audioSo, "_dayCrisisBgmClip", "BGM_Crisis") &&
                !TryBindClip(audioSo, "_dayCrisisBgmClip", "BGM_Normal"))
            {
                TryBindClip(audioSo, "_dayCrisisBgmClip", "BGM_Lobby");
            }

            if (!TryBindClip(audioSo, "_settlementBgmClip", "BGM_Settlement") &&
                !TryBindClip(audioSo, "_settlementBgmClip", "BGM_Lobby"))
            {
                TryBindClip(audioSo, "_settlementBgmClip", "BGM_Normal");
            }

            TryBindClip(audioSo, "_uiClickClip", "SFX_UiClick");
            TryBindClip(audioSo, "_uiPopupOpenCloseClip", "SFX_UiPopupOpenClose");
            TryBindClip(audioSo, "_storeDoorChimeClip", "SFX_StoreDoorChime");
            TryBindClip(audioSo, "_barcodeCheckoutClip", "SFX_BarcodeCheckout");
            TryBindClip(audioSo, "_workTaskCompleteClip", "SFX_WorkTaskComplete");
            TryBindClip(audioSo, "_paperFlipClip", "SFX_PaperFlip");
            TryBindClip(audioSo, "_pencilWriteClip", "SFX_PencilWrite");
            TryBindClip(audioSo, "_dayTitleTransitionClip", "SFX_DayTitleTransition");
            TryBindClip(audioSo, "_checkoutClickClip", "SFX_CheckoutClick");
            TryBindClip(audioSo, "_checkoutCoinClip", "SFX_CheckoutCoin");

            TryBindClip(audioSo, "_micRecordStartClip", "SFX_MicRecordStart");
            TryBindClip(audioSo, "_micRecordStopClip", "SFX_MicRecordStop");
            TryBindClip(audioSo, "_reactionAcceptClip", "SFX_ReactionAccept");
            TryBindClip(audioSo, "_reactionComplainClip", "SFX_ReactionComplain");
            TryBindClip(audioSo, "_reactionRefuseOrCrisisClip", "SFX_ReactionRefuseOrCrisis");

            TryBindClip(audioSo, "_employeeFootstepClip", "SFX_EmployeeFootstep");
            TryBindClip(audioSo, "_itemPickupOrPlaceClip", "SFX_ItemPickupOrPlace");
            audioSo.ApplyModifiedPropertiesWithoutUndo();
        }

        private static bool TryBindClip(SerializedObject audioSo, string propertyName, string baseFileName)
        {
            SerializedProperty prop = audioSo.FindProperty(propertyName);
            if (prop == null) return false;

            string[] exts = { ".mp3", ".ogg", ".wav" };
            for (int i = 0; i < exts.Length; i++)
            {
                string path = $"{AudioAssetDir}/{baseFileName}{exts[i]}";
                AudioClip clip = AssetDatabase.LoadAssetAtPath<AudioClip>(path);
                if (clip != null)
                {
                    prop.objectReferenceValue = clip;
                    return true;
                }
            }

            return false;
        }

        private static LobbyPanelPresenter BuildLobbyPanel(
            Transform parent,
            Font font,
            Font englishAccentFont,
            Sprite sprite,
            Sprite portraitSprite)
        {
            GameObject panelObj = CreatePanel("LobbyPanel", parent, new Color(0f, 0f, 0f, 0f), sprite);
            StretchFull(panelObj.GetComponent<RectTransform>());
            LobbyPanelPresenter presenter = panelObj.AddComponent<LobbyPanelPresenter>();

            // 1. 좌측 상단: 게임 제목 텍스트만 깔끔하게 배치 (배경/건물/캐릭터 박스는 비워둠)
            GameObject titleGroup = new GameObject("TitleGroup", typeof(RectTransform));
            titleGroup.transform.SetParent(panelObj.transform, false);
            SetRect(titleGroup.GetComponent<RectTransform>(), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(88f, -92f), new Vector2(960f, 280f));

            Text tagText = CreateText(
                "TagText",
                titleGroup.transform,
                englishAccentFont != null ? englishAccentFont : font,
                "24H  AI  CONVENIENCE  STORE",
                32,
                FontStyle.Bold,
                new Color(0.18f, 0.94f, 0.82f, 1f),
                TextAnchor.MiddleLeft);
            SetRect(tagText.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, 1f), new Vector2(4f, -10f), new Vector2(0f, 40f));
            Outline tagOutline = tagText.gameObject.AddComponent<Outline>();
            tagOutline.effectColor = new Color(0f, 0f, 0f, 0.65f);
            tagOutline.effectDistance = new Vector2(1.2f, -1.2f);

            Text titleText = CreateText(
                "TitleText",
                titleGroup.transform,
                font,
                "편의점 AI 매니저",
                84,
                FontStyle.Bold,
                new Color(0.98f, 0.99f, 1f, 1f),
                TextAnchor.MiddleLeft);
            SetRect(titleText.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, 1f), new Vector2(0f, -56f), new Vector2(0f, 114f));
            Outline titleOutline = titleText.gameObject.AddComponent<Outline>();
            titleOutline.effectColor = new Color(0f, 0f, 0f, 0.72f);
            titleOutline.effectDistance = new Vector2(1.8f, -1.8f);

            Text descText = CreateText(
                "SubtitleText",
                titleGroup.transform,
                font,
                "음성 지시와 감정 관리로 운영하는 편의점 시뮬레이션",
                24,
                FontStyle.Normal,
                new Color(0.94f, 0.97f, 1f, 1f),
                TextAnchor.MiddleLeft);
            SetRect(descText.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, 1f), new Vector2(4f, -178f), new Vector2(0f, 40f));
            Outline descOutline = descText.gameObject.AddComponent<Outline>();
            descOutline.effectColor = new Color(0f, 0f, 0f, 0.65f);
            descOutline.effectDistance = new Vector2(1.1f, -1.1f);

            // 2. 좌측 하단: 배경이 투명하고 글자만 보이는 게임 시작 / 게임 설정 / 게임 종료 버튼 3종
            Button startBtn = CreateTransparentTextButton(
                "StartGameButton",
                panelObj.transform,
                font,
                "게임 시작",
                38,
                Color.white,
                new Color(0.24f, 0.96f, 0.84f, 1f),
                TextAnchor.MiddleLeft);
            SetRect(startBtn.GetComponent<RectTransform>(), new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(92f, 264f), new Vector2(320f, 72f));

            Button settingsBtn = CreateTransparentTextButton(
                "SettingsButton",
                panelObj.transform,
                font,
                "게임 설정",
                36,
                new Color(0.92f, 0.96f, 1f, 1f),
                new Color(0.24f, 0.96f, 0.84f, 1f),
                TextAnchor.MiddleLeft);
            SetRect(settingsBtn.GetComponent<RectTransform>(), new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(92f, 180f), new Vector2(320f, 72f));

            Button quitBtn = CreateTransparentTextButton(
                "QuitGameButton",
                panelObj.transform,
                font,
                "게임 종료",
                36,
                new Color(0.86f, 0.90f, 0.96f, 1f),
                new Color(1f, 0.62f, 0.62f, 1f),
                TextAnchor.MiddleLeft);
            SetRect(quitBtn.GetComponent<RectTransform>(), new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(92f, 96f), new Vector2(320f, 72f));

            // 3. 우측 상단 모서리: 투명 배경의 ♪ BGM 온/오프 버튼
            Button bgmBtn = CreateTransparentTextButton(
                "BgmQuickButton",
                panelObj.transform,
                font,
                "♪",
                44,
                Color.white,
                new Color(0.24f, 0.96f, 0.84f, 1f),
                TextAnchor.MiddleCenter);
            SetRect(bgmBtn.GetComponent<RectTransform>(), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-36f, -36f), new Vector2(84f, 84f));
            Text bgmBtnLabel = bgmBtn.transform.Find("Label").GetComponent<Text>();

            SerializedObject so = new SerializedObject(presenter);
            so.FindProperty("panelRoot").objectReferenceValue = panelObj;
            so.FindProperty("startGameButton").objectReferenceValue = startBtn;
            so.FindProperty("settingsButton").objectReferenceValue = settingsBtn;
            so.FindProperty("quitGameButton").objectReferenceValue = quitBtn;
            so.FindProperty("bgmQuickButton").objectReferenceValue = bgmBtn;
            so.FindProperty("bgmQuickButtonLabel").objectReferenceValue = bgmBtnLabel;
            so.ApplyModifiedPropertiesWithoutUndo();

            return presenter;
        }

        private static PersonaSetupPanelPresenter BuildPersonaSetupPanel(
            Transform parent,
            Font font,
            Font englishAccentFont,
            Sprite sprite,
            Sprite portraitSprite)
        {
            // 게임 화면이 은은하게 비치는 반투명 어두운 배경 위에 클립보드 종이 이력서를 띄워 종이에 집중할 수 있게 한다.
            GameObject panelObj = CreatePanel("PersonaSetupPanel", parent, new Color(0.02f, 0.03f, 0.05f, 0.62f), sprite);
            StretchFull(panelObj.GetComponent<RectTransform>());
            PersonaSetupPanelPresenter presenter = panelObj.AddComponent<PersonaSetupPanelPresenter>();

            Color inkPrimary = new Color(0.14f, 0.13f, 0.12f, 1f);
            Color inkSecondary = new Color(0.36f, 0.34f, 0.30f, 1f);
            Color inkRule = new Color(0.24f, 0.22f, 0.20f, 0.48f);
            Color inkAccent = new Color(0.56f, 0.20f, 0.14f, 1f);
            Color paperFieldBg = new Color(0.99f, 0.98f, 0.94f, 0.62f);
            Color paperBtnBg = new Color(0.93f, 0.90f, 0.84f, 0.92f);

            // 클립보드 실사 이미지 (906x1326 비율 유지 -> 697x1020)
            GameObject clipboardObj = new GameObject("ResumeClipboard", typeof(RectTransform), typeof(Image));
            clipboardObj.transform.SetParent(panelObj.transform, false);
            SetRect(clipboardObj.GetComponent<RectTransform>(), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(697f, 1020f));
            Image clipboardImg = clipboardObj.GetComponent<Image>();
            if (_resumeClipboardSprite != null)
            {
                clipboardImg.sprite = _resumeClipboardSprite;
                clipboardImg.type = Image.Type.Simple;
                clipboardImg.preserveAspect = true;
                clipboardImg.color = Color.white;
            }
            else
            {
                clipboardImg.sprite = sprite;
                clipboardImg.color = new Color(0.94f, 0.91f, 0.85f, 1f);
            }

            // 클립보드 내부 실제 종이 영역(좌우 여백 84px, 상단 금속 클립 아래 172px, 하단 여백 92px -> 529 x 756)
            GameObject paperArea = new GameObject("PaperContentArea", typeof(RectTransform));
            paperArea.transform.SetParent(clipboardObj.transform, false);
            RectTransform paperRt = paperArea.GetComponent<RectTransform>();
            paperRt.anchorMin = Vector2.zero;
            paperRt.anchorMax = Vector2.one;
            paperRt.pivot = new Vector2(0.5f, 0.5f);
            paperRt.offsetMin = new Vector2(84f, 92f);
            paperRt.offsetMax = new Vector2(-84f, -172f);

            // 1. 문서 상단 헤더: "알바 채용 이력서" + 이중 인쇄선
            Text subHeader = CreatePaperText("ResumeDaySubHeader", paperArea.transform, font, "0일차  ·  신규 스태프 채용 심사표", 20, FontStyle.Normal, inkSecondary, TextAnchor.MiddleCenter);
            SetRect(subHeader.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -4f), new Vector2(0f, 30f));

            Text titleText = CreatePaperText("ResumeTitleText", paperArea.transform, font, "이   력   서", 44, FontStyle.Normal, inkPrimary, TextAnchor.MiddleCenter);
            SetRect(titleText.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -32f), new Vector2(0f, 56f));

            CreatePaperRule("HeaderRuleBold", paperArea.transform, sprite, -90f, 2.5f, new Color(0.18f, 0.16f, 0.15f, 0.78f));
            CreatePaperRule("HeaderRuleThin", paperArea.transform, sprite, -95f, 1f, inkRule);

            // 2. 프리셋 1·2·3 및 Random 선택 줄
            Text presetLabel = CreatePaperText("PresetRowLabel", paperArea.transform, font, "지원자 프리셋", 22, FontStyle.Normal, inkSecondary, TextAnchor.MiddleLeft);
            SetRect(presetLabel.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, -108f), new Vector2(128f, 40f));

            Button preset1Btn = CreatePaperButton("Preset1Button", paperArea.transform, font, sprite, "1", 23, paperBtnBg, inkPrimary, inkRule);
            SetRect(preset1Btn.GetComponent<RectTransform>(), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(130f, -108f), new Vector2(54f, 38f));

            Button preset2Btn = CreatePaperButton("Preset2Button", paperArea.transform, font, sprite, "2", 23, paperBtnBg, inkPrimary, inkRule);
            SetRect(preset2Btn.GetComponent<RectTransform>(), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(190f, -108f), new Vector2(54f, 38f));

            Button preset3Btn = CreatePaperButton("Preset3Button", paperArea.transform, font, sprite, "3", 23, paperBtnBg, inkPrimary, inkRule);
            SetRect(preset3Btn.GetComponent<RectTransform>(), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(250f, -108f), new Vector2(54f, 38f));

            Button randomBtn = CreatePaperButton("RandomButton", paperArea.transform, font, sprite, "Random", 23, new Color(0.89f, 0.85f, 0.78f, 0.95f), inkPrimary, inkRule);
            SetRect(randomBtn.GetComponent<RectTransform>(), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(0f, -108f), new Vector2(130f, 38f));

            CreatePaperRule("PresetBottomRule", paperArea.transform, sprite, -156f, 1f, inkRule);

            // 3. 상단 프로필 영역: 좌측 증명사진(3:4) + 우측 성명/시급 기입란
            GameObject portraitBorder = CreateFlatRect("PortraitFrameBorder", paperArea.transform, new Color(0.28f, 0.26f, 0.24f, 0.72f), sprite);
            SetRect(portraitBorder.GetComponent<RectTransform>(), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, -172f), new Vector2(162f, 204f));

            GameObject portraitMat = CreateFlatRect("PortraitPhotoMat", portraitBorder.transform, new Color(0.95f, 0.94f, 0.91f, 1f), sprite);
            SetRect(portraitMat.GetComponent<RectTransform>(), new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(-4f, -4f));

            GameObject portraitInner = CreateFlatRect("PortraitImage", portraitMat.transform, Color.white, portraitSprite != null ? portraitSprite : sprite);
            SetRect(portraitInner.GetComponent<RectTransform>(), new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(-8f, -8f));
            Image portraitImg = portraitInner.GetComponent<Image>();
            portraitImg.preserveAspect = true;

            // 우측 인적사항 (성명 + 시급)
            Text nameLabel = CreatePaperText("NameLabel", paperArea.transform, font, "성  명", 24, FontStyle.Normal, inkSecondary, TextAnchor.MiddleLeft);
            SetRect(nameLabel.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(182f, -172f), new Vector2(347f, 32f));

            InputField nameInput = CreatePaperInputField(
                "NameInputField",
                paperArea.transform,
                font,
                sprite,
                new Vector2(182f, -206f),
                new Vector2(347f, 56f),
                EmployeePersonaPresets.Preset1Name,
                "이름을 입력하세요 (최대 12자)",
                EmployeePersonaPresets.MaxNameLength,
                28,
                paperFieldBg,
                inkRule,
                inkPrimary,
                inkSecondary,
                multiLine: false);

            Text wageLabel = CreatePaperText("WageLabel", paperArea.transform, font, "일급 (1일 인건비)", 23, FontStyle.Normal, inkSecondary, TextAnchor.MiddleLeft);
            SetRect(wageLabel.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(182f, -276f), new Vector2(347f, 32f));

            GameObject wageBox = CreateFlatRect("WagePaperBox", paperArea.transform, new Color(0.96f, 0.93f, 0.87f, 0.72f), sprite);
            SetRect(wageBox.GetComponent<RectTransform>(), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(182f, -310f), new Vector2(347f, 66f));
            CreatePaperRule("WageUnderline", wageBox.transform, sprite, -64f, 1.5f, inkRule);

            Text wageValueText = CreatePaperText(
                "HourlyWageValueText",
                wageBox.transform,
                font,
                "예상 일급  20,000원  (심사 전)",
                24,
                FontStyle.Normal,
                inkAccent,
                TextAnchor.MiddleLeft);
            SetRect(wageValueText.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(-20f, -8f));

            CreatePaperRule("MidSectionRule", paperArea.transform, sprite, -396f, 1.5f, inkRule);

            // 4. 중단 영역: 성격 및 특징 (자유 서술 0/50자)
            Text traitLabel = CreatePaperText("TraitLabel", paperArea.transform, font, "성격 및 특기 사항 (자유 기입)", 25, FontStyle.Normal, inkPrimary, TextAnchor.MiddleLeft);
            SetRect(traitLabel.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, -410f), new Vector2(360f, 34f));

            string initialCounter = EmployeePersonaPresets.FormatTraitLengthCounter(EmployeePersonaPresets.Preset1Traits);
            Text traitCounterText = CreatePaperText("TraitLengthCounterText", paperArea.transform, font, initialCounter, 21, FontStyle.Normal, inkSecondary, TextAnchor.MiddleRight);
            SetRect(traitCounterText.rectTransform, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(0f, -412f), new Vector2(140f, 32f));

            InputField traitInput = CreatePaperInputField(
                "TraitInputField",
                paperArea.transform,
                font,
                sprite,
                new Vector2(0f, -448f),
                new Vector2(529f, 170f),
                EmployeePersonaPresets.Preset1Traits,
                "성격 및 특징을 입력하세요 (최대 50자)",
                EmployeePersonaPresets.MaxTraitLength,
                26,
                paperFieldBg,
                inkRule,
                inkPrimary,
                inkSecondary,
                multiLine: true);

            // 5. 하단 서약 문구 및 채용확정 버튼
            Text pledgeText = CreatePaperText(
                "ResumePledgeText",
                paperArea.transform,
                font,
                "위 지원자의 이력 사항을 확인하였으며, 1일차 편의점 근무 채용을 확정합니다.",
                18,
                FontStyle.Normal,
                inkSecondary,
                TextAnchor.MiddleCenter);
            SetRect(pledgeText.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 82f), new Vector2(0f, 38f));

            Button confirmStartBtn = CreatePaperButton(
                "ConfirmStartButton",
                paperArea.transform,
                font,
                sprite,
                "채용확정  ·  1일차 시작하기 →",
                26,
                new Color(0.14f, 0.38f, 0.34f, 0.96f),
                new Color(0.98f, 0.97f, 0.94f, 1f),
                new Color(0.08f, 0.24f, 0.21f, 1f));
            SetRect(confirmStartBtn.GetComponent<RectTransform>(), new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 12f), new Vector2(0f, 62f));

            SerializedObject so = new SerializedObject(presenter);
            so.FindProperty("_panelRoot").objectReferenceValue = panelObj;
            so.FindProperty("_preset1Button").objectReferenceValue = preset1Btn;
            so.FindProperty("_preset2Button").objectReferenceValue = preset2Btn;
            so.FindProperty("_preset3Button").objectReferenceValue = preset3Btn;
            so.FindProperty("_randomButton").objectReferenceValue = randomBtn;
            so.FindProperty("_portraitImage").objectReferenceValue = portraitImg;
            so.FindProperty("_nameInputField").objectReferenceValue = nameInput;
            so.FindProperty("_traitInputField").objectReferenceValue = traitInput;
            so.FindProperty("_traitLengthCounterText").objectReferenceValue = traitCounterText;
            so.FindProperty("_hourlyWageValueText").objectReferenceValue = wageValueText;
            so.FindProperty("_confirmStartButton").objectReferenceValue = confirmStartBtn;
            so.ApplyModifiedPropertiesWithoutUndo();

            return presenter;
        }

        private static GameObject CreateFlatRect(string name, Transform parent, Color color, Sprite sprite)
        {
            GameObject go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            Image img = go.GetComponent<Image>();
            img.sprite = sprite;
            if (sprite != null && sprite.border != Vector4.zero)
            {
                img.type = Image.Type.Sliced;
                img.pixelsPerUnitMultiplier = 1f;
            }
            else
            {
                img.type = Image.Type.Simple;
            }
            img.color = color;
            return go;
        }

        private static void CreatePaperRule(string name, Transform parent, Sprite sprite, float topOffsetY, float thickness, Color color)
        {
            GameObject line = CreateFlatRect(name, parent, color, sprite);
            line.GetComponent<Image>().raycastTarget = false;
            SetRect(line.GetComponent<RectTransform>(), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, topOffsetY), new Vector2(0f, thickness));
        }

        private static Text CreatePaperText(
            string name,
            Transform parent,
            Font font,
            string content,
            int fontSize,
            FontStyle style,
            Color color,
            TextAnchor alignment)
        {
            GameObject go = new GameObject(name, typeof(RectTransform), typeof(Text));
            go.transform.SetParent(parent, false);
            Text txt = go.GetComponent<Text>();
            txt.font = font;
            txt.text = content;
            txt.fontSize = fontSize;
            txt.fontStyle = style;
            txt.color = color;
            txt.alignment = alignment;
            txt.horizontalOverflow = HorizontalWrapMode.Wrap;
            txt.verticalOverflow = VerticalWrapMode.Overflow;
            txt.raycastTarget = false;
            return txt;
        }

        private static Button CreatePaperButton(
            string name,
            Transform parent,
            Font font,
            Sprite sprite,
            string label,
            int fontSize,
            Color bgColor,
            Color textColor,
            Color borderColor,
            FontStyle labelStyle = FontStyle.Normal,
            float borderInset = 3f)
        {
            GameObject borderGo = CreateFlatRect(name, parent, borderColor, sprite);
            GameObject fillGo = CreateFlatRect("Fill", borderGo.transform, bgColor, sprite);
            SetRect(fillGo.GetComponent<RectTransform>(), new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(-borderInset, -borderInset));
            Image fillImg = fillGo.GetComponent<Image>();

            Button btn = borderGo.AddComponent<Button>();
            btn.targetGraphic = fillImg;
            ColorBlock cb = btn.colors;
            cb.normalColor = Color.white;
            cb.highlightedColor = new Color(0.94f, 0.92f, 0.88f, 1f);
            cb.pressedColor = new Color(0.84f, 0.81f, 0.76f, 1f);
            cb.selectedColor = Color.white;
            btn.colors = cb;

            Text txt = CreatePaperText("Label", fillGo.transform, font, label, fontSize, labelStyle, textColor, TextAnchor.MiddleCenter);
            StretchFull(txt.rectTransform);
            return btn;
        }

        private static InputField CreatePaperInputField(
            string name,
            Transform parent,
            Font font,
            Sprite sprite,
            Vector2 topLeftAnchoredPos,
            Vector2 size,
            string defaultText,
            string placeholderContent,
            int maxChars,
            int fontSize,
            Color bgColor,
            Color borderColor,
            Color textColor,
            Color placeholderColor,
            bool multiLine)
        {
            GameObject borderObj = CreateFlatRect(name + "_Border", parent, borderColor, sprite);
            SetRect(borderObj.GetComponent<RectTransform>(), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), topLeftAnchoredPos, size);

            GameObject inputBg = CreateFlatRect(name, borderObj.transform, bgColor, sprite);
            SetRect(inputBg.GetComponent<RectTransform>(), new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(-3f, -3f));

            InputField inputField = inputBg.AddComponent<InputField>();
            inputField.characterLimit = maxChars;
            inputField.lineType = multiLine ? InputField.LineType.MultiLineSubmit : InputField.LineType.SingleLine;
            inputField.caretColor = textColor;
            inputField.customCaretColor = true;
            inputField.caretWidth = 2;
            inputField.selectionColor = new Color(0.14f, 0.45f, 0.40f, 0.28f);
            Navigation inputNav = inputField.navigation;
            inputNav.mode = Navigation.Mode.None;
            inputField.navigation = inputNav;

            TextAnchor anchor = multiLine ? TextAnchor.UpperLeft : TextAnchor.MiddleLeft;
            Vector2 pad = multiLine ? new Vector2(-24f, -24f) : new Vector2(-20f, -8f);

            Text placeholder = CreatePaperText("Placeholder", inputBg.transform, font, placeholderContent, fontSize - 2, FontStyle.Italic, placeholderColor, anchor);
            SetRect(placeholder.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(0.5f, 0.5f), Vector2.zero, pad);

            Text inputText = CreatePaperText("InputText", inputBg.transform, font, defaultText, fontSize, FontStyle.Normal, textColor, anchor);
            inputText.supportRichText = false;
            inputText.horizontalOverflow = multiLine ? HorizontalWrapMode.Wrap : HorizontalWrapMode.Overflow;
            inputText.verticalOverflow = multiLine ? VerticalWrapMode.Truncate : VerticalWrapMode.Overflow;
            inputText.lineSpacing = multiLine ? 1.32f : 1.0f;
            SetRect(inputText.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(0.5f, 0.5f), Vector2.zero, pad);

            inputField.textComponent = inputText;
            inputField.placeholder = placeholder;
            inputField.targetGraphic = inputBg.GetComponent<Image>();
            inputField.text = defaultText;
            return inputField;
        }

        private static InputField CreateStyledInputField(
            string name,
            Transform parent,
            Font font,
            Sprite sprite,
            Vector2 topLeftAnchoredPos,
            Vector2 size,
            string defaultText,
            string placeholderContent,
            int maxChars)
        {
            GameObject borderObj = CreatePanel(name + "_Border", parent, new Color(0.32f, 0.40f, 0.52f, 1f), sprite);
            SetRect(borderObj.GetComponent<RectTransform>(), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), topLeftAnchoredPos, size);

            GameObject inputBg = CreatePanel(name, borderObj.transform, new Color(0.06f, 0.09f, 0.14f, 1f), sprite);
            SetRect(inputBg.GetComponent<RectTransform>(), new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(-4f, -4f));

            InputField inputField = inputBg.AddComponent<InputField>();
            inputField.characterLimit = maxChars;

            Text placeholder = CreateText("Placeholder", inputBg.transform, font, placeholderContent, 18, FontStyle.Italic, new Color(0.48f, 0.55f, 0.64f, 1f), TextAnchor.MiddleLeft);
            SetRect(placeholder.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(-24f, -8f));

            Text inputText = CreateText("InputText", inputBg.transform, font, defaultText, 19, FontStyle.Normal, Color.white, TextAnchor.MiddleLeft);
            inputText.supportRichText = false;
            SetRect(inputText.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(-24f, -8f));

            inputField.textComponent = inputText;
            inputField.placeholder = placeholder;
            inputField.targetGraphic = inputBg.GetComponent<Image>();
            inputField.text = defaultText;
            return inputField;
        }

        private static GameObject CreatePostItNoteCard(
            string name,
            Transform parent,
            Sprite fallbackSprite,
            Vector2 anchorMin,
            Vector2 anchorMax,
            Vector2 pivot,
            Vector2 anchoredPos,
            Vector2 size,
            float tiltDegrees,
            Color tintColor,
            out Transform contentArea,
            float topPad = 54f,
            float bottomPad = 34f,
            float sidePad = 44f,
            float contentSupersample = 2f)
        {
            GameObject noteObj = new GameObject(name, typeof(RectTransform), typeof(Image));
            noteObj.transform.SetParent(parent, false);
            RectTransform rt = noteObj.GetComponent<RectTransform>();
            SetRect(rt, anchorMin, anchorMax, pivot, anchoredPos, size);
            rt.localEulerAngles = new Vector3(0f, 0f, tiltDegrees);

            Image img = noteObj.GetComponent<Image>();
            if (_postItNoteSprite != null)
            {
                img.sprite = _postItNoteSprite;
                img.type = Image.Type.Simple;
                img.color = tintColor;
            }
            else
            {
                img.sprite = fallbackSprite;
                img.type = Image.Type.Simple;
                img.color = new Color(0.99f, 0.96f, 0.80f, 0.96f);
            }

            float scale = Mathf.Max(1f, contentSupersample);
            GameObject inner = new GameObject("PostItContent", typeof(RectTransform));
            inner.transform.SetParent(noteObj.transform, false);
            RectTransform innerRt = inner.GetComponent<RectTransform>();
            innerRt.anchorMin = new Vector2(0.5f, 0.5f);
            innerRt.anchorMax = new Vector2(0.5f, 0.5f);
            innerRt.pivot = new Vector2(0.5f, 0.5f);
            innerRt.anchoredPosition = new Vector2(0f, (bottomPad - topPad) * 0.5f);
            innerRt.sizeDelta = new Vector2(
                Mathf.Max(40f, size.x - sidePad * 2f) * scale,
                Mathf.Max(40f, size.y - topPad - bottomPad) * scale);
            innerRt.localScale = new Vector3(1f / scale, 1f / scale, 1f);
            contentArea = inner.transform;
            return noteObj;
        }

        private static InGameHudPresenter BuildInGameHud(
            Transform parent,
            Font uiFont,
            Font paperFont,
            Sprite whiteSprite,
            Sprite smoothRectSprite)
        {
            GameObject hudObj = new GameObject("InGameHud", typeof(RectTransform));
            hudObj.transform.SetParent(parent, false);
            StretchFull(hudObj.GetComponent<RectTransform>());
            InGameHudPresenter presenter = hudObj.AddComponent<InGameHudPresenter>();

            Color inkPrimary = new Color(0.14f, 0.13f, 0.11f, 1f);
            Color inkSecondary = new Color(0.30f, 0.27f, 0.23f, 1f);
            Color inkAccent = new Color(0.58f, 0.19f, 0.13f, 1f);
            Color inkRule = new Color(0.24f, 0.21f, 0.17f, 0.34f);
            Color paperBtnBg = new Color(0.96f, 0.92f, 0.81f, 0.95f);

            // 1. 좌측 상단 포스트잇 (계산대 3D 모니터로 시간·매출 표시를 이전하여 좌상단 2D HUD에서는 비활성화)
            GameObject topBarCard = CreatePostItNoteCard(
                "TopStoreBar",
                hudObj.transform,
                smoothRectSprite,
                new Vector2(0f, 1f),
                new Vector2(0f, 1f),
                new Vector2(0f, 1f),
                new Vector2(24f, -14f),
                new Vector2(428f, 282f),
                tiltDegrees: 1.8f,
                tintColor: Color.white,
                out Transform topContent,
                topPad: 56f,
                bottomPad: 34f,
                sidePad: 44f,
                contentSupersample: 2f);
            topBarCard.SetActive(false);

            GameObject dayBadge = CreateFlatRect("DayBadge", topContent, new Color(0.12f, 0.52f, 0.45f, 0.94f), smoothRectSprite);
            SetRect(dayBadge.GetComponent<RectTransform>(), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 0f), new Vector2(304f, 70f));
            Text dayText = CreatePaperText("DayLabelText", dayBadge.transform, paperFont, "1일차 영업 중", 40, FontStyle.Normal, new Color(0.99f, 0.98f, 0.94f, 1f), TextAnchor.MiddleCenter);
            StretchFull(dayText.rectTransform);

            Button cmdBtn = CreatePaperButton("OpenCommandOverlayBtn", topContent, paperFont, smoothRectSprite, "[Tab] 텍스트 지시", 36, paperBtnBg, inkPrimary, inkRule, FontStyle.Normal, borderInset: 5f);
            SetRect(cmdBtn.GetComponent<RectTransform>(), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(0f, 0f), new Vector2(328f, 70f));

            CreatePaperRule("TopNoteRule", topContent, smoothRectSprite, -90f, 6f, inkRule);

            Text timerText = CreatePaperText("TimerText", topContent, paperFont, "08:00 (낮)  ·  남은 02:00", 50, FontStyle.Normal, inkPrimary, TextAnchor.MiddleCenter);
            SetRect(timerText.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -124f), new Vector2(0f, 84f));

            Text balanceText = CreatePaperText("BalanceText", topContent, paperFont, "현재 50,000원  /  목표 80,000원", 44, FontStyle.Normal, inkAccent, TextAnchor.MiddleCenter);
            SetRect(balanceText.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -228f), new Vector2(0f, 78f));

            // 2. Center subtle crosshair dot for 1st-person store view
            GameObject crosshair = CreatePanel("CrosshairDot", hudObj.transform, new Color(1f, 1f, 1f, 0.65f), whiteSprite);
            crosshair.GetComponent<Image>().raycastTarget = false;
            SetRect(crosshair.GetComponent<RectTransform>(), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(6f, 6f));

            // 3. 우측 상단 포스트잇 (2x 슈퍼샘플링 + 여유 있는 좌우 여백으로 우측 잘림 방지)
            CreatePostItNoteCard(
                "EmployeeStatusCard",
                hudObj.transform,
                smoothRectSprite,
                new Vector2(1f, 1f),
                new Vector2(1f, 1f),
                new Vector2(1f, 1f),
                new Vector2(-24f, -14f),
                new Vector2(496f, 380f),
                tiltDegrees: -1.8f,
                tintColor: new Color(1f, 0.99f, 0.96f, 1f),
                out Transform empContent,
                topPad: 58f,
                bottomPad: 38f,
                sidePad: 48f,
                contentSupersample: 2f);

            Text empHeader = CreatePaperText("EmployeeHeaderText", empContent, paperFont, "김민수  ·  성격: 성실함", 40, FontStyle.Normal, inkPrimary, TextAnchor.UpperLeft);
            empHeader.lineSpacing = 1.15f;
            SetRect(empHeader.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, 0f), new Vector2(0f, 102f));

            Text roleText = CreatePaperText("CurrentRoleText", empContent, paperFont, "현재 업무: 기본 대기 (IDLE)", 36, FontStyle.Normal, inkSecondary, TextAnchor.MiddleLeft);
            SetRect(roleText.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, -110f), new Vector2(548f, 60f));

            GameObject moveBadgeObj = CreateFlatRect("MoveBadge", empContent, new Color(0.26f, 0.33f, 0.42f, 0.94f), smoothRectSprite);
            SetRect(moveBadgeObj.GetComponent<RectTransform>(), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(0f, -110f), new Vector2(216f, 60f));
            Text moveBadgeTxt = CreatePaperText("MoveBadgeText", moveBadgeObj.transform, paperFont, "위치 대기", 34, FontStyle.Normal, Color.white, TextAnchor.MiddleCenter);
            StretchFull(moveBadgeTxt.rectTransform);

            CreatePaperRule("EmpNoteRule", empContent, smoothRectSprite, -184f, 6f, inkRule);

            Image stressFill;
            Text stressVal;
            BuildStatRow(empContent, paperFont, smoothRectSprite, "스트레스", -216f, new Color(0.18f, 0.68f, 0.44f, 1f), "25 (안정)", out stressFill, out stressVal);

            Image fatigueFill;
            Text fatigueVal;
            BuildStatRow(empContent, paperFont, smoothRectSprite, "피로도", -312f, new Color(0.88f, 0.50f, 0.16f, 1f), "15", out fatigueFill, out fatigueVal);

            Image loyaltyFill;
            Text loyaltyVal;
            BuildStatRow(empContent, paperFont, smoothRectSprite, "충성도", -408f, new Color(0.20f, 0.52f, 0.86f, 1f), "70", out loyaltyFill, out loyaltyVal);

            // 4. 하단 중앙 음성 인식 · 안내 도크 (수평 다크 HUD + 2x 텍스트 슈퍼샘플링으로 작은 창에서도 선명하게)
            GameObject voiceDock = CreatePanel("VoiceFeedbackDock", hudObj.transform, new Color(0.07f, 0.10f, 0.16f, 0.90f), whiteSprite);
            SetRect(voiceDock.GetComponent<RectTransform>(), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 24f), new Vector2(980f, 136f));

            GameObject voiceDockContent = new GameObject("VoiceDockContent", typeof(RectTransform));
            voiceDockContent.transform.SetParent(voiceDock.transform, false);
            RectTransform voiceContentRt = voiceDockContent.GetComponent<RectTransform>();
            voiceContentRt.anchorMin = new Vector2(0.5f, 0.5f);
            voiceContentRt.anchorMax = new Vector2(0.5f, 0.5f);
            voiceContentRt.pivot = new Vector2(0.5f, 0.5f);
            voiceContentRt.anchoredPosition = Vector2.zero;
            voiceContentRt.sizeDelta = new Vector2(1960f, 272f);
            voiceContentRt.localScale = new Vector3(0.5f, 0.5f, 1f);

            GameObject stageBadge = CreatePanel("VoiceStageBadge", voiceDockContent.transform, new Color(0.24f, 0.29f, 0.36f, 1f), whiteSprite);
            stageBadge.GetComponent<Image>().pixelsPerUnitMultiplier = 1.1f;
            SetRect(stageBadge.GetComponent<RectTransform>(), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(36f, -28f), new Vector2(464f, 76f));
            Text stageTxt = CreatePaperText("VoiceStageText", stageBadge.transform, uiFont, "[R/V] 마이크 대기 중", 36, FontStyle.Normal, Color.white, TextAnchor.MiddleCenter);
            StretchFull(stageTxt.rectTransform);

            Text transcriptTxt = CreatePaperText("TranscriptText", voiceDockContent.transform, uiFont, "인식 문장: -", 38, FontStyle.Normal, new Color(0.92f, 0.95f, 0.99f, 1f), TextAnchor.MiddleLeft);
            SetRect(transcriptTxt.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, 1f), new Vector2(528f, -28f), new Vector2(-564f, 76f));

            GameObject bannerObj = CreatePanel("FeedbackBanner", voiceDockContent.transform, new Color(0.15f, 0.21f, 0.30f, 0.96f), whiteSprite);
            bannerObj.GetComponent<Image>().pixelsPerUnitMultiplier = 1.1f;
            SetRect(bannerObj.GetComponent<RectTransform>(), new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 28f), new Vector2(-72f, 124f));
            Text bannerTxt = CreatePaperText("FeedbackBannerText", bannerObj.transform, uiFont, "[안내]  [R] 키(누른 채 말하기) 또는 [V] 키로 음성 지시하거나 [Tab] 키로 텍스트 명령창을 여세요.", 38, FontStyle.Normal, Color.white, TextAnchor.MiddleLeft);
            SetRect(bannerTxt.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(-56f, -16f));

            SerializedObject so = new SerializedObject(presenter);
            so.FindProperty("hudRoot").objectReferenceValue = hudObj;
            so.FindProperty("dayLabelText").objectReferenceValue = dayText;
            so.FindProperty("timerText").objectReferenceValue = timerText;
            so.FindProperty("balanceText").objectReferenceValue = balanceText;
            so.FindProperty("openCommandOverlayButton").objectReferenceValue = cmdBtn;
            so.FindProperty("employeeHeaderText").objectReferenceValue = empHeader;
            so.FindProperty("currentRoleText").objectReferenceValue = roleText;
            so.FindProperty("moveBadgeBackground").objectReferenceValue = moveBadgeObj.GetComponent<Image>();
            so.FindProperty("moveBadgeText").objectReferenceValue = moveBadgeTxt;
            so.FindProperty("stressFillImage").objectReferenceValue = stressFill;
            so.FindProperty("stressValueText").objectReferenceValue = stressVal;
            so.FindProperty("fatigueFillImage").objectReferenceValue = fatigueFill;
            so.FindProperty("fatigueValueText").objectReferenceValue = fatigueVal;
            so.FindProperty("loyaltyFillImage").objectReferenceValue = loyaltyFill;
            so.FindProperty("loyaltyValueText").objectReferenceValue = loyaltyVal;
            so.FindProperty("voiceStageBadgeBg").objectReferenceValue = stageBadge.GetComponent<Image>();
            so.FindProperty("voiceStageText").objectReferenceValue = stageTxt;
            so.FindProperty("transcriptText").objectReferenceValue = transcriptTxt;
            so.FindProperty("feedbackBannerBg").objectReferenceValue = bannerObj.GetComponent<Image>();
            so.FindProperty("feedbackBannerText").objectReferenceValue = bannerTxt;
            so.ApplyModifiedPropertiesWithoutUndo();

            return presenter;
        }

        private static void BuildStatRow(
            Transform parent,
            Font font,
            Sprite sprite,
            string label,
            float topOffset,
            Color barColor,
            string defaultVal,
            out Image fillImg,
            out Text valTxt)
        {
            Color inkPrimary = new Color(0.14f, 0.13f, 0.11f, 1f);
            Text lbl = CreatePaperText(label + "_Label", parent, font, label, 40, FontStyle.Normal, inkPrimary, TextAnchor.MiddleLeft);
            SetRect(lbl.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, topOffset), new Vector2(158f, 58f));

            GameObject track = CreateFlatRect(label + "_Track", parent, new Color(0.24f, 0.20f, 0.16f, 0.22f), sprite);
            SetRect(track.GetComponent<RectTransform>(), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(168f, topOffset - 14f), new Vector2(380f, 30f));

            GameObject fillObj = CreateFlatRect(label + "_Fill", track.transform, barColor, sprite);
            StretchFull(fillObj.GetComponent<RectTransform>());
            fillImg = fillObj.GetComponent<Image>();
            fillImg.type = Image.Type.Filled;
            fillImg.fillMethod = Image.FillMethod.Horizontal;
            fillImg.fillOrigin = (int)Image.OriginHorizontal.Left;
            fillImg.fillAmount = 0.25f;

            valTxt = CreatePaperText(label + "_Value", parent, font, defaultVal, 38, FontStyle.Normal, inkPrimary, TextAnchor.MiddleRight);
            SetRect(valTxt.rectTransform, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(0f, topOffset), new Vector2(236f, 58f));
        }

        private static CommandOverlayPresenter BuildCommandOverlay(Transform parent, Font font, Sprite sprite)
        {
            GameObject dimBg = CreatePanel("CommandOverlay", parent, new Color(0.03f, 0.05f, 0.09f, 0.68f), sprite);
            StretchFull(dimBg.GetComponent<RectTransform>());
            CommandOverlayPresenter presenter = dimBg.AddComponent<CommandOverlayPresenter>();

            GameObject modal = CreatePanel("CommandModalCard", dimBg.transform, new Color(0.11f, 0.15f, 0.22f, 0.98f), sprite);
            SetRect(modal.GetComponent<RectTransform>(), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(720f, 310f));

            Text header = CreateText("ModalHeader", modal.transform, font, "보조 텍스트 업무 지시창   (마이크 대신 직접 명령 전달)", 22, FontStyle.Bold, Color.white, TextAnchor.MiddleLeft);
            SetRect(header.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, 1f), new Vector2(28f, -22f), new Vector2(-160f, 36f));

            Button closeBtn = CreateButton("CloseOverlayButton", modal.transform, font, sprite, "닫기 [Esc]", 16, new Color(0.25f, 0.30f, 0.38f, 1f), Color.white);
            SetRect(closeBtn.GetComponent<RectTransform>(), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-24f, -20f), new Vector2(112f, 38f));

            GameObject inputBg = CreatePanel("CommandInputField", modal.transform, new Color(0.06f, 0.09f, 0.14f, 1f), sprite);
            SetRect(inputBg.GetComponent<RectTransform>(), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(28f, -86f), new Vector2(510f, 54f));
            InputField inputField = inputBg.AddComponent<InputField>();

            Text placeholder = CreateText("Placeholder", inputBg.transform, font, "예: 민수야 계산대 좀 봐줘 / 진열대 채워줘 / 잠깐 쉬어...", 18, FontStyle.Italic, new Color(0.50f, 0.57f, 0.66f, 1f), TextAnchor.MiddleLeft);
            SetRect(placeholder.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(-28f, -10f));

            Text inputText = CreateText("InputText", inputBg.transform, font, string.Empty, 19, FontStyle.Normal, Color.white, TextAnchor.MiddleLeft);
            inputText.supportRichText = false;
            SetRect(inputText.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(-28f, -10f));

            inputField.textComponent = inputText;
            inputField.placeholder = placeholder;
            inputField.targetGraphic = inputBg.GetComponent<Image>();

            Button submitBtn = CreateButton("SubmitCommandButton", modal.transform, font, sprite, "지시 전달", 19, new Color(0.06f, 0.65f, 0.57f, 1f), Color.white);
            SetRect(submitBtn.GetComponent<RectTransform>(), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-24f, -86f), new Vector2(142f, 54f));

            Text quickLabel = CreateText("QuickTitle", modal.transform, font, "편의점 공통 업무 빠른 지시 버튼:", 16, FontStyle.Normal, new Color(0.72f, 0.79f, 0.88f, 1f), TextAnchor.MiddleLeft);
            SetRect(quickLabel.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, 0f), new Vector2(28f, 96f), new Vector2(-56f, 28f));

            Button qCheckout = CreateButton("QuickCheckoutButton", modal.transform, font, sprite, "계산 지시 (Checkout)", 17, new Color(0.16f, 0.44f, 0.74f, 1f), Color.white);
            SetRect(qCheckout.GetComponent<RectTransform>(), new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(28f, 32f), new Vector2(208f, 50f));

            Button qRestock = CreateButton("QuickRestockButton", modal.transform, font, sprite, "진열 지시 (Restock)", 17, new Color(0.16f, 0.54f, 0.44f, 1f), Color.white);
            SetRect(qRestock.GetComponent<RectTransform>(), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(-2f, 32f), new Vector2(208f, 50f));

            Button qCancel = CreateButton("CancelWorkButton", modal.transform, font, sprite, "휴식 · 대기 (Rest)", 17, new Color(0.46f, 0.34f, 0.20f, 1f), Color.white);
            SetRect(qCancel.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-24f, 32f), new Vector2(212f, 50f));

            SerializedObject so = new SerializedObject(presenter);
            so.FindProperty("overlayRoot").objectReferenceValue = dimBg;
            so.FindProperty("commandInputField").objectReferenceValue = inputField;
            so.FindProperty("submitButton").objectReferenceValue = submitBtn;
            so.FindProperty("quickCheckoutButton").objectReferenceValue = qCheckout;
            so.FindProperty("quickRestockButton").objectReferenceValue = qRestock;
            so.FindProperty("cancelWorkButton").objectReferenceValue = qCancel;
            so.FindProperty("closeButton").objectReferenceValue = closeBtn;
            so.ApplyModifiedPropertiesWithoutUndo();

            return presenter;
        }

        private static SettlementPanelPresenter BuildSettlementPanel(
            Transform parent,
            Font uiFont,
            Font paperFont,
            Sprite sprite)
        {
            // 배경은 투명(alpha 0)으로 두고 전용 검은 3D 포스기 카메라(PosSettlementCamera)가 뒤에서 보이도록 구성
            GameObject rootBg = CreateFlatRect("SettlementPanel", parent, new Color(0.02f, 0.025f, 0.04f, 0f), sprite);
            rootBg.GetComponent<Image>().raycastTarget = false;
            StretchFull(rootBg.GetComponent<RectTransform>());
            SettlementPanelPresenter presenter = rootBg.AddComponent<SettlementPanelPresenter>();

            Sprite smoothSprite = _smoothRectSprite != null ? _smoothRectSprite : sprite;

            // 1. 상단 중앙 타이틀: [ 1일차 결과 및 정산 ]
            GameObject titleHolder = new GameObject("SettlementTitleHolder", typeof(RectTransform));
            titleHolder.transform.SetParent(rootBg.transform, false);
            RectTransform titleHolderRt = titleHolder.GetComponent<RectTransform>();
            SetRect(titleHolderRt, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -34f), new Vector2(1800f, 140f));
            titleHolderRt.localScale = new Vector3(0.5f, 0.5f, 1f);

            Text screenTitle = CreatePaperText("SettlementScreenTitle", titleHolder.transform, uiFont, "[ 1일차 결과 및 정산 ]", 76, FontStyle.Normal, Color.white, TextAnchor.MiddleCenter);
            StretchFull(screenTitle.rectTransform);

            // 2. 1단계: 중앙 3D 포스기 클릭 영역 + 화살표 안내 텍스트 (클릭 시 영수증 출력)
            GameObject posHitObj = new GameObject("PosClickAreaButton", typeof(RectTransform), typeof(Image));
            posHitObj.transform.SetParent(rootBg.transform, false);
            SetRect(posHitObj.GetComponent<RectTransform>(), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, -20f), new Vector2(760f, 660f));
            Image hitImg = posHitObj.GetComponent<Image>();
            hitImg.color = new Color(1f, 1f, 1f, 0f);
            hitImg.raycastTarget = true;
            Button posClickBtn = posHitObj.AddComponent<Button>();
            posClickBtn.transition = Selectable.Transition.None;

            GameObject promptRoot = new GameObject("PosClickPrompt", typeof(RectTransform));
            promptRoot.transform.SetParent(rootBg.transform, false);
            RectTransform promptRt = promptRoot.GetComponent<RectTransform>();
            SetRect(promptRt, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 0.5f), new Vector2(235f, 40f), new Vector2(960f, 220f));
            promptRt.localScale = new Vector3(0.5f, 0.5f, 1f);

            Text promptTxt = CreatePaperText(
                "PosClickPromptText",
                promptRoot.transform,
                paperFont,
                "←  [ 포스기 클릭 ]\n      영수증 출력하기",
                64,
                FontStyle.Normal,
                new Color(1f, 0.94f, 0.66f, 1f),
                TextAnchor.MiddleLeft);
            promptTxt.lineSpacing = 1.25f;
            StretchFull(promptTxt.rectTransform);

            // 3. 2단계: 포스기 → 정산 내역 점선 화살표
            GameObject dashedArrow = new GameObject("DashedArrowIndicator", typeof(RectTransform));
            dashedArrow.transform.SetParent(rootBg.transform, false);
            RectTransform arrowRt = dashedArrow.GetComponent<RectTransform>();
            SetRect(arrowRt, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-58f, 48f), new Vector2(500f, 120f));
            arrowRt.localScale = new Vector3(0.5f, 0.5f, 1f);

            Text arrowTxt = CreatePaperText("DashedArrowText", dashedArrow.transform, uiFont, "- - - - - ▸", 62, FontStyle.Normal, new Color(0.92f, 0.95f, 1f, 0.88f), TextAnchor.MiddleCenter);
            StretchFull(arrowTxt.rectTransform);
            dashedArrow.SetActive(false);

            // 4. 2단계: 우측 [ 정산 내역 ] 영수증 시트 + [ 다음 → ] 버튼 (와이어프레임 1:1 반영)
            GameObject receiptRoot = new GameObject("ReceiptSheetContainer", typeof(RectTransform), typeof(CanvasGroup));
            receiptRoot.transform.SetParent(rootBg.transform, false);
            SetRect(receiptRoot.GetComponent<RectTransform>(), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(400f, -26f), new Vector2(740f, 820f));
            CanvasGroup receiptCg = receiptRoot.GetComponent<CanvasGroup>();
            receiptCg.alpha = 0f;

            // 2x 슈퍼샘플링 콘텐츠 컨테이너
            GameObject receiptInner = new GameObject("ReceiptInner2x", typeof(RectTransform));
            receiptInner.transform.SetParent(receiptRoot.transform, false);
            RectTransform innerRt = receiptInner.GetComponent<RectTransform>();
            innerRt.anchorMin = new Vector2(0.5f, 0.5f);
            innerRt.anchorMax = new Vector2(0.5f, 0.5f);
            innerRt.pivot = new Vector2(0.5f, 0.5f);
            innerRt.sizeDelta = new Vector2(1480f, 1640f);
            innerRt.localScale = new Vector3(0.5f, 0.5f, 1f);

            Text receiptHeader = CreatePaperText("ReceiptHeaderTitle", receiptInner.transform, uiFont, "[ 정산 내역 ]", 54, FontStyle.Normal, Color.white, TextAnchor.MiddleLeft);
            SetRect(receiptHeader.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, 1f), new Vector2(20f, 0f), new Vector2(-40f, 80f));

            // 영수증 종이 카드
            GameObject paperBorder = CreateFlatRect("ReceiptPaperBorder", receiptInner.transform, new Color(0.86f, 0.84f, 0.78f, 0.96f), smoothSprite);
            SetRect(paperBorder.GetComponent<RectTransform>(), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -92f), new Vector2(-20f, 1280f));

            GameObject paperCard = CreateFlatRect("ReceiptPaperCard", paperBorder.transform, new Color(0.98f, 0.97f, 0.93f, 0.98f), smoothSprite);
            SetRect(paperCard.GetComponent<RectTransform>(), Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(-10f, -10f));

            Color inkPrimary = new Color(0.12f, 0.12f, 0.11f, 1f);
            Color inkAccent = new Color(0.10f, 0.45f, 0.36f, 1f);
            Color inkRule = new Color(0.20f, 0.20f, 0.18f, 0.32f);

            Text goalTxt = CreatePaperText("GoalValueText", paperCard.transform, paperFont, "목표 :  80,000원", 62, FontStyle.Normal, inkPrimary, TextAnchor.MiddleLeft);
            SetRect(goalTxt.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -44f), new Vector2(-96f, 96f));

            CreatePaperRule("GoalRule", paperCard.transform, smoothSprite, -156f, 5f, inkRule);

            Text currentTxt = CreatePaperText("CurrentValueText", paperCard.transform, paperFont, "현재 :  50,000원  (순이익 +0원)", 58, FontStyle.Normal, inkAccent, TextAnchor.MiddleLeft);
            SetRect(currentTxt.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -180f), new Vector2(-96f, 96f));

            CreatePaperRule("CurrentRule", paperCard.transform, smoothSprite, -294f, 5f, inkRule);

            // 클릭 가능한 [ 추가정보 ] 토글 버튼 (클릭 시 품목별 판매·재고 상세 내역 출력)
            GameObject extraBtnObj = CreateFlatRect("ExtraInfoToggleButton", paperCard.transform, new Color(0.93f, 0.91f, 0.84f, 0.95f), smoothSprite);
            SetRect(extraBtnObj.GetComponent<RectTransform>(), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -324f), new Vector2(-84f, 146f));
            Button extraToggleBtn = extraBtnObj.AddComponent<Button>();
            ColorBlock extraCb = extraToggleBtn.colors;
            extraCb.normalColor = Color.white;
            extraCb.highlightedColor = new Color(0.95f, 0.93f, 0.86f, 1f);
            extraCb.pressedColor = new Color(0.88f, 0.85f, 0.78f, 1f);
            extraToggleBtn.colors = extraCb;

            Text extraSummaryTxt = CreatePaperText(
                "ExtraInfoSummaryText",
                extraBtnObj.transform,
                uiFont,
                "추가정보 :  당일 매출 +0원\n↳  클릭 시 품목별 판매·재고 정산내역 출력  ▾",
                38,
                FontStyle.Normal,
                inkPrimary,
                TextAnchor.MiddleLeft);
            extraSummaryTxt.lineSpacing = 1.24f;
            SetRect(extraSummaryTxt.rectTransform, Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(-48f, -16f));

            // 클릭 시 펼쳐지는 상세 품목별 판매·재고 영수증 내역 박스
            GameObject detailBox = CreateFlatRect("ExtraInfoDetailBox", paperCard.transform, new Color(0.94f, 0.93f, 0.88f, 0.96f), smoothSprite);
            SetRect(detailBox.GetComponent<RectTransform>(), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -492f), new Vector2(-84f, 736f));

            Text detailBodyTxt = CreatePaperText("ExtraInfoDetailBodyText", detailBox.transform, uiFont, "상세 정산 내역 준비 중...", 32, FontStyle.Normal, inkPrimary, TextAnchor.UpperLeft);
            detailBodyTxt.lineSpacing = 1.28f;
            SetRect(detailBodyTxt.rectTransform, Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(-48f, -40f));
            detailBox.SetActive(false);

            // 하단 [ 다음 → ] 메인 버튼 (1일차 종료 시 2일차로 진행!)
            Button nextDayBtn = CreatePaperButton(
                "NextDayButton",
                receiptInner.transform,
                uiFont,
                smoothSprite,
                "다음 (2일차 영업)  →",
                46,
                new Color(0.08f, 0.58f, 0.49f, 1f),
                Color.white,
                new Color(0.75f, 0.95f, 0.90f, 0.45f),
                FontStyle.Normal,
                borderInset: 6f);
            SetRect(nextDayBtn.GetComponent<RectTransform>(), new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 92f), new Vector2(-20f, 134f));
            Text nextDayLabel = nextDayBtn.transform.Find("Fill/Label").GetComponent<Text>();

            // 보조 링크 2종 (엔딩 미리보기 / 메인 로비)
            Button viewEndingBtn = CreateTransparentTextButton("ViewEndingButton", receiptInner.transform, uiFont, "엔딩 결과 바로보기", 34, new Color(0.76f, 0.82f, 0.90f, 0.88f), new Color(1f, 0.82f, 0.42f, 1f), TextAnchor.MiddleLeft);
            SetRect(viewEndingBtn.GetComponent<RectTransform>(), new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(20f, 10f), new Vector2(460f, 66f));

            Button returnLobbyBtn = CreateTransparentTextButton("ReturnLobbyButton", receiptInner.transform, uiFont, "메인 로비로 이동", 34, new Color(0.76f, 0.82f, 0.90f, 0.88f), new Color(1f, 0.62f, 0.62f, 1f), TextAnchor.MiddleRight);
            SetRect(returnLobbyBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-20f, 10f), new Vector2(460f, 66f));

            receiptRoot.SetActive(false);

            SerializedObject so = new SerializedObject(presenter);
            so.FindProperty("panelRoot").objectReferenceValue = rootBg;
            so.FindProperty("screenTitleText").objectReferenceValue = screenTitle;
            so.FindProperty("posClickButton").objectReferenceValue = posClickBtn;
            so.FindProperty("posPromptRoot").objectReferenceValue = promptRoot;
            so.FindProperty("posPromptArrowRect").objectReferenceValue = promptRt;
            so.FindProperty("dashedArrowRoot").objectReferenceValue = dashedArrow;
            so.FindProperty("receiptSheetRoot").objectReferenceValue = receiptRoot;
            so.FindProperty("receiptCanvasGroup").objectReferenceValue = receiptCg;
            so.FindProperty("goalValueText").objectReferenceValue = goalTxt;
            so.FindProperty("currentValueText").objectReferenceValue = currentTxt;
            so.FindProperty("extraInfoToggleButton").objectReferenceValue = extraToggleBtn;
            so.FindProperty("extraInfoSummaryText").objectReferenceValue = extraSummaryTxt;
            so.FindProperty("extraInfoDetailBox").objectReferenceValue = detailBox;
            so.FindProperty("extraInfoDetailBodyText").objectReferenceValue = detailBodyTxt;
            so.FindProperty("nextDayButton").objectReferenceValue = nextDayBtn;
            so.FindProperty("nextDayButtonLabel").objectReferenceValue = nextDayLabel;
            so.FindProperty("viewEndingButton").objectReferenceValue = viewEndingBtn;
            so.FindProperty("returnLobbyButton").objectReferenceValue = returnLobbyBtn;
            so.ApplyModifiedPropertiesWithoutUndo();

            return presenter;
        }

        private static EndingPanelPresenter BuildEndingPanel(Transform parent, Font font, Sprite sprite)
        {
            GameObject dimBg = CreatePanel("EndingPanel", parent, new Color(0.03f, 0.05f, 0.10f, 0.96f), sprite);
            StretchFull(dimBg.GetComponent<RectTransform>());
            EndingPanelPresenter presenter = dimBg.AddComponent<EndingPanelPresenter>();

            GameObject card = CreatePanel("EndingCard", dimBg.transform, new Color(0.10f, 0.14f, 0.21f, 0.99f), sprite);
            SetRect(card.GetComponent<RectTransform>(), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(960f, 680f));

            // 1. 상단 엔딩 구분 배너
            GameObject headerBanner = CreatePanel("EndingHeaderBanner", card.transform, new Color(0.10f, 0.56f, 0.40f, 1f), sprite);
            SetRect(headerBanner.GetComponent<RectTransform>(), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), Vector2.zero, new Vector2(0f, 102f));

            Text headerTitle = CreateText(
                "EndingHeaderTitleText",
                headerBanner.transform,
                font,
                "노말엔딩 1  ·  성공 엔딩 (7일차 완수 + 알바 스트레스 완화)",
                27,
                FontStyle.Bold,
                Color.white,
                TextAnchor.MiddleCenter);
            SetRect(headerTitle.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -14f), new Vector2(-40f, 40f));

            Text conditionSummary = CreateText(
                "EndingConditionSummaryText",
                headerBanner.transform,
                font,
                "달성 조건 : 7일차 목표 금액 완수  +  알바 스트레스 지수 완화 (60 미만 유지)",
                16,
                FontStyle.Normal,
                new Color(0.92f, 0.97f, 0.95f, 1f),
                TextAnchor.MiddleCenter);
            SetRect(conditionSummary.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 14f), new Vector2(-40f, 30f));

            // 2. 중앙 상단 컷신 플레이스홀더 영역 (추후 2D 애니메이션 / 3D 녹화 영상 삽입 영역)
            GameObject cutsceneBox = CreatePanel("CutscenePlaceholderBox", card.transform, new Color(0.06f, 0.08f, 0.13f, 1f), sprite);
            SetRect(cutsceneBox.GetComponent<RectTransform>(), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -118f), new Vector2(888f, 152f));

            Text cutsceneText = CreateText(
                "CutscenePlaceholderText",
                cutsceneBox.transform,
                font,
                "[ 컷신 슬롯 : 노말엔딩 1 (성공 · 스트레스 완화) ]\n추후 2D 애니메이션 또는 3D 동작 녹화 영상이 재생될 영역입니다.",
                19,
                FontStyle.Bold,
                new Color(0.68f, 0.78f, 0.90f, 1f),
                TextAnchor.MiddleCenter);
            cutsceneText.lineSpacing = 1.35f;
            SetRect(cutsceneText.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(-36f, -20f));

            // 3. 중앙 하단 텍스트 출력 박스 (알바 성격 + 스트레스 지수 + 결말 텍스트)
            GameObject narrativeBox = CreatePanel("EndingNarrativeBox", card.transform, new Color(0.07f, 0.10f, 0.16f, 1f), sprite);
            SetRect(narrativeBox.GetComponent<RectTransform>(), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -284f), new Vector2(888f, 224f));

            Text personaSummaryTxt = CreateText(
                "PersonaSummaryText",
                narrativeBox.transform,
                font,
                "알바: 김민수 (성실·모범형)  |  성격: \"성실하고 예의 바르지만 반복 재촉에는 스트레스를 받는다.\"\n최종 스트레스 지수: 28 / 100  |  최종 잔액: 92,000원 (목표: 80,000원)",
                18,
                FontStyle.Normal,
                new Color(0.98f, 0.84f, 0.34f, 1f),
                TextAnchor.UpperLeft);
            personaSummaryTxt.lineSpacing = 1.25f;
            SetRect(personaSummaryTxt.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -14f), new Vector2(-44f, 52f));

            Text narrativeBodyTxt = CreateText(
                "EndingNarrativeBodyText",
                narrativeBox.transform,
                font,
                "엔딩 텍스트 로딩 중...",
                19,
                FontStyle.Normal,
                new Color(0.92f, 0.96f, 1f, 1f),
                TextAnchor.UpperLeft);
            narrativeBodyTxt.lineSpacing = 1.38f;
            SetRect(narrativeBodyTxt.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(0.5f, 0.5f), new Vector2(0f, -31f), new Vector2(-44f, -90f));

            // 4. 데모용 4대 엔딩 즉시 전환 버튼 줄 (현재 알바 성격 그대로 4가지 엔딩 텍스트 확인)
            Button prevNormal1Btn = CreateButton("PreviewNormal1Button", card.transform, font, sprite, "노말1: 완수+완화", 16, new Color(0.10f, 0.50f, 0.36f, 1f), Color.white);
            SetRect(prevNormal1Btn.GetComponent<RectTransform>(), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(-336f, 98f), new Vector2(212f, 44f));

            Button prevNormal2Btn = CreateButton("PreviewNormal2Button", card.transform, font, sprite, "노말2: 완수+악화", 16, new Color(0.68f, 0.40f, 0.12f, 1f), Color.white);
            SetRect(prevNormal2Btn.GetComponent<RectTransform>(), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(-112f, 98f), new Vector2(212f, 44f));

            Button prevBad1Btn = CreateButton("PreviewBad1Button", card.transform, font, sprite, "실패1: 금액 미달", 16, new Color(0.52f, 0.22f, 0.28f, 1f), Color.white);
            SetRect(prevBad1Btn.GetComponent<RectTransform>(), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(112f, 98f), new Vector2(212f, 44f));

            Button prevBad2Btn = CreateButton("PreviewBad2Button", card.transform, font, sprite, "실패2: 스트레스100", 16, new Color(0.68f, 0.14f, 0.16f, 1f), Color.white);
            SetRect(prevBad2Btn.GetComponent<RectTransform>(), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(336f, 98f), new Vector2(212f, 44f));

            // 5. 하단 다시 시작 / 메인 로비 복귀 버튼
            Button retryGameBtn = CreateButton("RetryGameButton", card.transform, font, sprite, "다시 시작", 20, new Color(0.06f, 0.65f, 0.57f, 1f), Color.white);
            SetRect(retryGameBtn.GetComponent<RectTransform>(), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(-224f, 24f), new Vector2(420f, 54f));

            Button lobbyBtn = CreateButton("ReturnLobbyButton", card.transform, font, sprite, "메인 로비로 복귀", 20, new Color(0.24f, 0.30f, 0.39f, 1f), Color.white);
            SetRect(lobbyBtn.GetComponent<RectTransform>(), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(224f, 24f), new Vector2(420f, 54f));

            SerializedObject endingSo = new SerializedObject(presenter);
            endingSo.FindProperty("_panelRoot").objectReferenceValue = dimBg;
            endingSo.FindProperty("_headerBanner").objectReferenceValue = headerBanner.GetComponent<Image>();
            endingSo.FindProperty("_headerTitleText").objectReferenceValue = headerTitle;
            endingSo.FindProperty("_conditionSummaryText").objectReferenceValue = conditionSummary;
            endingSo.FindProperty("_cutscenePlaceholderText").objectReferenceValue = cutsceneText;
            endingSo.FindProperty("_personaSummaryText").objectReferenceValue = personaSummaryTxt;
            endingSo.FindProperty("_narrativeBodyText").objectReferenceValue = narrativeBodyTxt;
            endingSo.FindProperty("_previewNormal1Button").objectReferenceValue = prevNormal1Btn;
            endingSo.FindProperty("_previewNormal2Button").objectReferenceValue = prevNormal2Btn;
            endingSo.FindProperty("_previewBad1Button").objectReferenceValue = prevBad1Btn;
            endingSo.FindProperty("_previewBad2Button").objectReferenceValue = prevBad2Btn;
            endingSo.FindProperty("_retryGameButton").objectReferenceValue = retryGameBtn;
            endingSo.FindProperty("_returnLobbyButton").objectReferenceValue = lobbyBtn;
            endingSo.ApplyModifiedPropertiesWithoutUndo();

            return presenter;
        }

        private static PausePanelPresenter BuildPausePanel(Transform parent, Font font, Sprite sprite)
        {
            // 게임 진행 화면을 그대로 두고 어둡게 덮는 전체 화면 딤 오버레이 (중앙 카드 없음)
            GameObject dimBg = CreatePanel("PausePanel", parent, new Color(0.02f, 0.03f, 0.06f, 0.66f), sprite);
            StretchFull(dimBg.GetComponent<RectTransform>());
            PausePanelPresenter presenter = dimBg.AddComponent<PausePanelPresenter>();

            // 1. 좌측 상단: 첫 화면(로비) 제목과 완전히 동일한 위치·크기·스타일의 '일시정지' 타이틀
            GameObject titleGroup = new GameObject("TitleGroup", typeof(RectTransform));
            titleGroup.transform.SetParent(dimBg.transform, false);
            SetRect(titleGroup.GetComponent<RectTransform>(), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(88f, -92f), new Vector2(960f, 280f));

            Text title = CreateText(
                "PauseTitle",
                titleGroup.transform,
                font,
                "일시정지",
                84,
                FontStyle.Bold,
                new Color(0.98f, 0.99f, 1f, 1f),
                TextAnchor.MiddleLeft);
            SetRect(title.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, 1f), new Vector2(0f, -56f), new Vector2(0f, 114f));
            Outline titleOutline = title.gameObject.AddComponent<Outline>();
            titleOutline.effectColor = new Color(0f, 0f, 0f, 0.72f);
            titleOutline.effectDistance = new Vector2(1.8f, -1.8f);

            // 2. 좌측 하단: 첫 화면(로비) 버튼 3종과 완전히 동일한 위치·크기·투명 호버 스타일
            Button resumeBtn = CreateTransparentTextButton(
                "ResumeButton",
                dimBg.transform,
                font,
                "계속하기",
                38,
                Color.white,
                new Color(0.24f, 0.96f, 0.84f, 1f),
                TextAnchor.MiddleLeft);
            SetRect(resumeBtn.GetComponent<RectTransform>(), new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(92f, 264f), new Vector2(320f, 72f));

            Button settingsBtn = CreateTransparentTextButton(
                "OpenSettingsButton",
                dimBg.transform,
                font,
                "설정",
                36,
                new Color(0.92f, 0.96f, 1f, 1f),
                new Color(0.24f, 0.96f, 0.84f, 1f),
                TextAnchor.MiddleLeft);
            SetRect(settingsBtn.GetComponent<RectTransform>(), new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(92f, 180f), new Vector2(320f, 72f));

            Button lobbyBtn = CreateTransparentTextButton(
                "ReturnLobbyButton",
                dimBg.transform,
                font,
                "종료",
                36,
                new Color(0.86f, 0.90f, 0.96f, 1f),
                new Color(1f, 0.62f, 0.62f, 1f),
                TextAnchor.MiddleLeft);
            SetRect(lobbyBtn.GetComponent<RectTransform>(), new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(92f, 96f), new Vector2(320f, 72f));

            SerializedObject so = new SerializedObject(presenter);
            so.FindProperty("panelRoot").objectReferenceValue = dimBg;
            so.FindProperty("resumeButton").objectReferenceValue = resumeBtn;
            so.FindProperty("openSettingsButton").objectReferenceValue = settingsBtn;
            so.FindProperty("returnLobbyButton").objectReferenceValue = lobbyBtn;
            so.ApplyModifiedPropertiesWithoutUndo();

            return presenter;
        }

        private static SettingsPanelPresenter BuildSettingsPanel(Transform parent, Font font, Sprite sprite)
        {
            GameObject dimBg = CreatePanel("SettingsPanel", parent, new Color(0.03f, 0.05f, 0.09f, 0.82f), sprite);
            StretchFull(dimBg.GetComponent<RectTransform>());
            SettingsPanelPresenter presenter = dimBg.AddComponent<SettingsPanelPresenter>();

            GameObject card = CreatePanel("SettingsCard", dimBg.transform, new Color(0.11f, 0.15f, 0.22f, 0.99f), sprite);
            SetRect(card.GetComponent<RectTransform>(), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(640f, 470f));

            Text title = CreateText("SettingsTitle", card.transform, font, "환경 설정   (사운드 · 감도 · 마이크 장치)", 24, FontStyle.Bold, Color.white, TextAnchor.MiddleLeft);
            SetRect(title.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, 1f), new Vector2(28f, -24f), new Vector2(-160f, 38f));

            Button closeBtn = CreateButton("CloseSettingsButton", card.transform, font, sprite, "닫기 [Esc]", 16, new Color(0.25f, 0.30f, 0.38f, 1f), Color.white);
            SetRect(closeBtn.GetComponent<RectTransform>(), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-24f, -22f), new Vector2(112f, 38f));

            Slider volSlider;
            Text volValue;
            BuildSliderRow(card.transform, font, sprite, "마스터 볼륨", -94f, 0f, 1f, 1f, "100%", out volSlider, out volValue);

            Slider bgmSlider;
            Text bgmValue;
            BuildSliderRow(card.transform, font, sprite, "배경음 볼륨", -150f, 0f, 1f, 0.75f, "75%", out bgmSlider, out bgmValue);

            Slider sfxSlider;
            Text sfxValue;
            BuildSliderRow(card.transform, font, sprite, "효과음 볼륨", -206f, 0f, 1f, 1f, "100%", out sfxSlider, out sfxValue);

            Slider sensSlider;
            Text sensValue;
            BuildSliderRow(
                card.transform,
                font,
                sprite,
                "마우스 감도",
                -262f,
                SettingsPanelPresenter.MinMouseSensitivity,
                SettingsPanelPresenter.MaxMouseSensitivity,
                1.0f,
                "1.00x",
                out sensSlider,
                out sensValue);

            Button micBtn = CreateButton("CycleMicButton", card.transform, font, sprite, "마이크 입력 장치 확인 중...", 16, new Color(0.16f, 0.23f, 0.33f, 1f), new Color(0.90f, 0.95f, 1f, 1f));
            SetRect(micBtn.GetComponent<RectTransform>(), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 48f), new Vector2(584f, 56f));
            Text micBtnLabel = micBtn.transform.Find("Label").GetComponent<Text>();

            SerializedObject so = new SerializedObject(presenter);
            so.FindProperty("panelRoot").objectReferenceValue = dimBg;
            so.FindProperty("masterVolumeSlider").objectReferenceValue = volSlider;
            so.FindProperty("masterVolumeValueText").objectReferenceValue = volValue;
            so.FindProperty("bgmVolumeSlider").objectReferenceValue = bgmSlider;
            so.FindProperty("bgmVolumeValueText").objectReferenceValue = bgmValue;
            so.FindProperty("sfxVolumeSlider").objectReferenceValue = sfxSlider;
            so.FindProperty("sfxVolumeValueText").objectReferenceValue = sfxValue;
            so.FindProperty("mouseSensitivitySlider").objectReferenceValue = sensSlider;
            so.FindProperty("mouseSensitivityValueText").objectReferenceValue = sensValue;
            so.FindProperty("cycleMicrophoneButton").objectReferenceValue = micBtn;
            so.FindProperty("microphoneDeviceText").objectReferenceValue = micBtnLabel;
            so.FindProperty("closeButton").objectReferenceValue = closeBtn;
            so.ApplyModifiedPropertiesWithoutUndo();

            return presenter;
        }

        private static void BuildSliderRow(
            Transform parent,
            Font font,
            Sprite sprite,
            string label,
            float topOffset,
            float minVal,
            float maxVal,
            float defaultVal,
            string defaultText,
            out Slider slider,
            out Text valueText)
        {
            Text lbl = CreateText(label + "_Label", parent, font, label, 18, FontStyle.Bold, new Color(0.84f, 0.89f, 0.95f, 1f), TextAnchor.MiddleLeft);
            SetRect(lbl.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(28f, topOffset), new Vector2(140f, 32f));

            GameObject sliderObj = new GameObject(label + "_Slider", typeof(RectTransform));
            sliderObj.transform.SetParent(parent, false);
            SetRect(sliderObj.GetComponent<RectTransform>(), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(176f, topOffset - 6f), new Vector2(340f, 22f));

            GameObject bg = CreatePanel("Background", sliderObj.transform, new Color(0.18f, 0.22f, 0.30f, 1f), sprite);
            StretchFull(bg.GetComponent<RectTransform>());

            GameObject fillArea = new GameObject("Fill Area", typeof(RectTransform));
            fillArea.transform.SetParent(sliderObj.transform, false);
            StretchFull(fillArea.GetComponent<RectTransform>());

            GameObject fill = CreatePanel("Fill", fillArea.transform, new Color(0.06f, 0.65f, 0.57f, 1f), sprite);
            StretchFull(fill.GetComponent<RectTransform>());

            GameObject handleArea = new GameObject("Handle Slide Area", typeof(RectTransform));
            handleArea.transform.SetParent(sliderObj.transform, false);
            StretchFull(handleArea.GetComponent<RectTransform>());

            GameObject handle = CreatePanel("Handle", handleArea.transform, Color.white, sprite);
            SetRect(handle.GetComponent<RectTransform>(), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(24f, 32f));

            slider = sliderObj.AddComponent<Slider>();
            slider.minValue = minVal;
            slider.maxValue = maxVal;
            slider.value = defaultVal;
            slider.fillRect = fill.GetComponent<RectTransform>();
            slider.handleRect = handle.GetComponent<RectTransform>();
            slider.targetGraphic = handle.GetComponent<Image>();

            valueText = CreateText(label + "_Value", parent, font, defaultText, 18, FontStyle.Bold, new Color(0.96f, 0.84f, 0.36f, 1f), TextAnchor.MiddleRight);
            SetRect(valueText.rectTransform, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-28f, topOffset), new Vector2(86f, 32f));
        }

        private static GameObject BuildWorldStatusHierarchy(Font font, Sprite sprite)
        {
            GameObject root = new GameObject("PF_EmployeeWorldStatusUI");
            Canvas worldCanvas = root.AddComponent<Canvas>();
            worldCanvas.renderMode = RenderMode.WorldSpace;
            RectTransform rootRect = root.GetComponent<RectTransform>();
            rootRect.sizeDelta = new Vector2(420f, 130f);
            root.transform.localScale = new Vector3(0.0045f, 0.0045f, 0.0045f);

            EmployeeWorldStatusPresenter presenter = root.AddComponent<EmployeeWorldStatusPresenter>();

            GameObject headerBg = CreatePanel("StatusHeaderBadge", root.transform, new Color(0.10f, 0.42f, 0.32f, 0.92f), sprite);
            headerBg.GetComponent<Image>().raycastTarget = false;
            SetRect(headerBg.GetComponent<RectTransform>(), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 6f), new Vector2(310f, 44f));

            Text headerTxt = CreateText("StatusHeaderText", headerBg.transform, font, "김민수  ·  대기/휴식 [안정]", 21, FontStyle.Bold, Color.white, TextAnchor.MiddleCenter);
            headerTxt.raycastTarget = false;
            StretchFull(headerTxt.rectTransform);

            GameObject bubbleObj = CreatePanel("SpeechBubble", root.transform, new Color(0.12f, 0.18f, 0.26f, 0.95f), sprite);
            bubbleObj.GetComponent<Image>().raycastTarget = false;
            SetRect(bubbleObj.GetComponent<RectTransform>(), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -4f), new Vector2(410f, 62f));

            Text bubbleTxt = CreateText("SpeechBubbleText", bubbleObj.transform, font, "\"네! 바로 계산대 보겠습니다.\"", 19, FontStyle.Bold, new Color(0.96f, 0.98f, 1f, 1f), TextAnchor.MiddleCenter);
            bubbleTxt.raycastTarget = false;
            SetRect(bubbleTxt.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(-20f, -8f));
            bubbleObj.SetActive(false);

            SerializedObject so = new SerializedObject(presenter);
            so.FindProperty("statusHeaderBg").objectReferenceValue = headerBg.GetComponent<Image>();
            so.FindProperty("statusHeaderText").objectReferenceValue = headerTxt;
            so.FindProperty("speechBubbleRoot").objectReferenceValue = bubbleObj;
            so.FindProperty("speechBubbleBg").objectReferenceValue = bubbleObj.GetComponent<Image>();
            so.FindProperty("speechBubbleText").objectReferenceValue = bubbleTxt;
            so.ApplyModifiedPropertiesWithoutUndo();

            return root;
        }

        private static void BuildWorkScene(
            GameObject savedUiPrefab,
            GameObject savedWorldUiPrefab,
            Font uiFont,
            Font paperFont,
            Sprite whiteSprite)
        {
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            GameObject lightObj = new GameObject("Directional Light");
            Light dirLight = lightObj.AddComponent<Light>();
            dirLight.type = LightType.Directional;
            dirLight.intensity = 1.0f;
            dirLight.shadows = LightShadows.Soft;
            lightObj.transform.eulerAngles = new Vector3(45f, -35f, 0f);
            RenderSettings.sun = dirLight;

            const string skyPath = "Assets/_Project/HaJongUk/Assets/TimeTestSky.mat";
            Material skyMat = AssetDatabase.LoadAssetAtPath<Material>(skyPath);
            if (skyMat != null)
            {
                RenderSettings.skybox = skyMat;
            }
            else
            {
                Shader procSkyShader = Shader.Find("Skybox/Procedural");
                if (procSkyShader != null)
                {
                    RenderSettings.skybox = new Material(procSkyShader);
                }
            }

            GameObject eventSystemObj = new GameObject("EventSystem");
            eventSystemObj.AddComponent<EventSystem>();
            eventSystemObj.AddComponent<InputSystemUIInputModule>();

            // 1. 한국형 편의점 3D 맵 복사 (없으면 기본 바닥으로 폴백)
            bool hasStoreMap = TryImportConvenienceStoreMap(scene, out GameObject storeMapRoot, out Dictionary<string, int> spawnedItemCounts);
            GameObject stageRoot = new GameObject("Demo_StoreStage");

            Transform counterTarget;
            Transform shelfTarget;
            Transform restTarget;
            Camera cam = null;
            PlayerRigController rigCtrl = null;
            Renderer playerVisRenderer = null;
            Component cursorLockAdapter = null;

            if (hasStoreMap)
            {
                // 1-A. 플레이어 1인칭 캡슐 (계산대 안쪽 스폰 — WASD 이동 + 마우스 시점 + 왼쪽 통로로 매장 자유 이동)
                GameObject playerRigPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerRigPrefabPath);
                if (playerRigPrefab != null)
                {
                    GameObject playerInstance = (GameObject)PrefabUtility.InstantiatePrefab(playerRigPrefab);
                    playerInstance.name = "PlayerRig";
                    playerInstance.transform.position = UnifiedPlayerSpawnPos;
                    playerInstance.transform.rotation = Quaternion.Euler(UnifiedPlayerSpawnEuler);

                    GameObject playerVisual = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                    playerVisual.name = "PlayerVisualCapsule";
                    playerVisual.transform.SetParent(playerInstance.transform, false);
                    playerVisual.transform.localPosition = new Vector3(0f, 0.9f, 0f);
                    playerVisual.transform.localScale = new Vector3(0.6f, 0.9f, 0.6f);
                    Collider playerVisCol = playerVisual.GetComponent<Collider>();
                    if (playerVisCol != null) Object.DestroyImmediate(playerVisCol);

                    Material playerMat = AssetDatabase.LoadAssetAtPath<Material>(PlayerVisualMatPath);
                    playerVisRenderer = playerVisual.GetComponent<Renderer>();
                    if (playerMat != null && playerVisRenderer != null)
                    {
                        playerVisRenderer.sharedMaterial = playerMat;
                    }

                    rigCtrl = playerInstance.GetComponent<PlayerRigController>();
                    playerVisRenderer = ConfigurePlayerAstronautVisual(playerInstance, rigCtrl, playerVisRenderer);

                    cam = playerInstance.GetComponentInChildren<Camera>(true);
                    if (cam != null)
                    {
                        cam.clearFlags = CameraClearFlags.Skybox;
                        cam.backgroundColor = new Color(0.14f, 0.18f, 0.24f, 1f);
                        cam.fieldOfView = 70f;
                        cam.farClipPlane = 1000f;
                    }

                    Type adapterType = Type.GetType("PlayerUiCursorLockAdapter, Assembly-CSharp");
                    if (adapterType != null)
                    {
                        cursorLockAdapter = playerInstance.AddComponent(adapterType);
                    }
                }

                counterTarget = CreateEmptyWaypoint(stageRoot.transform, "Target_Counter", UnifiedEmployeeCashierPos);
                shelfTarget = CreateEmptyWaypoint(stageRoot.transform, "Target_Shelf", new Vector3(-0.90f, 0f, 0.65f));
                restTarget = CreateEmptyWaypoint(stageRoot.transform, "Target_Rest", new Vector3(-0.90f, 0f, -1.55f));
            }
            else
            {
                GameObject floor = GameObject.CreatePrimitive(PrimitiveType.Plane);
                floor.name = "StoreFloor";
                floor.transform.SetParent(stageRoot.transform);
                floor.transform.localScale = new Vector3(1.2f, 1f, 0.9f);

                counterTarget = CreateZoneMarker(stageRoot.transform, "Target_Counter", new Vector3(-2.6f, 0f, 0.8f), new Vector3(1.5f, 0.9f, 0.8f));
                shelfTarget = CreateZoneMarker(stageRoot.transform, "Target_Shelf", new Vector3(2.6f, 0f, 1.2f), new Vector3(1.4f, 1.6f, 0.6f));
                restTarget = CreateZoneMarker(stageRoot.transform, "Target_Rest", new Vector3(0f, 0f, -0.8f), new Vector3(1.1f, 0.45f, 0.8f));
            }

            if (cam == null)
            {
                GameObject camObj = new GameObject("Main Camera");
                camObj.tag = "MainCamera";
                cam = camObj.AddComponent<Camera>();
                cam.clearFlags = CameraClearFlags.Skybox;
                cam.backgroundColor = new Color(0.14f, 0.18f, 0.24f, 1f);
                cam.fieldOfView = 60f;
                cam.farClipPlane = 1000f;
                camObj.transform.position = new Vector3(0f, 2.0f, -6.0f);
                camObj.transform.eulerAngles = new Vector3(5f, 0f, 0f);
                camObj.AddComponent<AudioListener>();
            }

            // 2. 알바 직원 캡슐 (초록 유니폼, NavMeshAgent + EmployeeMovementController 탑재 — 음성·LLM 명령 이동 연동)
            GameObject npcRoot = new GameObject("Demo_Employee_NPC");
            npcRoot.transform.SetParent(stageRoot.transform);
            npcRoot.transform.position = restTarget.position;

            NavMeshAgent employeeAgent = npcRoot.AddComponent<NavMeshAgent>();
            employeeAgent.radius = 0.24f;
            employeeAgent.height = 1.75f;
            employeeAgent.speed = 3.2f;
            employeeAgent.acceleration = 14f;
            employeeAgent.angularSpeed = 480f;
            employeeAgent.stoppingDistance = 0.12f;
            employeeAgent.avoidancePriority = 5;
            employeeAgent.obstacleAvoidanceType = ObstacleAvoidanceType.NoObstacleAvoidance;

            EmployeeMovementController employeeMovement = npcRoot.AddComponent<EmployeeMovementController>();
            MovementProfile moveProfile = AssetDatabase.LoadAssetAtPath<MovementProfile>(EmployeeMovementProfilePath);
            if (moveProfile != null)
            {
                SerializedObject moveSo = new SerializedObject(employeeMovement);
                SerializedProperty profileProp = moveSo.FindProperty("profile");
                if (profileProp != null)
                {
                    profileProp.objectReferenceValue = moveProfile;
                    moveSo.ApplyModifiedPropertiesWithoutUndo();
                }
            }

            GameObject npcVisual = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            npcVisual.name = "EmployeeVisualCapsule";
            npcVisual.transform.SetParent(npcRoot.transform, false);
            npcVisual.transform.localPosition = new Vector3(0f, 0.72f, 0f);
            npcVisual.transform.localScale = new Vector3(0.76f, 0.72f, 0.76f);
            Collider npcCol = npcVisual.GetComponent<Collider>();
            if (npcCol != null) Object.DestroyImmediate(npcCol);

            Material employeeMat = AssetDatabase.LoadAssetAtPath<Material>(EmployeeUniformMatPath);
            if (employeeMat != null)
            {
                Renderer empRenderer = npcVisual.GetComponent<Renderer>();
                if (empRenderer != null) empRenderer.sharedMaterial = employeeMat;
            }

            GameObject worldUiInstance = (GameObject)PrefabUtility.InstantiatePrefab(savedWorldUiPrefab);
            EmployeeWorldStatusPresenter worldPresenter = worldUiInstance.GetComponent<EmployeeWorldStatusPresenter>();
            SerializedObject worldSo = new SerializedObject(worldPresenter);
            worldSo.FindProperty("followTarget").objectReferenceValue = npcRoot.transform;
            worldSo.ApplyModifiedPropertiesWithoutUndo();

            GameObject uiInstance = (GameObject)PrefabUtility.InstantiatePrefab(savedUiPrefab);
            StoreUiSessionController uiController = uiInstance.GetComponent<StoreUiSessionController>();

            // 3. 손님(빨강) · 보행자(파랑) 캡슐 NPC 시스템 + 런타임 NavMesh 생성
            NpcPopulationController npcPopulation = hasStoreMap
                ? BuildConvenienceStoreCustomerNpcSystem(stageRoot.transform, storeMapRoot)
                : null;

            GameObject navObj = new GameObject("Environment_Navigation");
            NavMeshSurface navSurface = navObj.AddComponent<NavMeshSurface>();
            navSurface.collectObjects = CollectObjects.All;
            navSurface.useGeometry = NavMeshCollectGeometry.PhysicsColliders;
            navSurface.layerMask = 1;
            navSurface.overrideVoxelSize = true;
            navSurface.voxelSize = 0.05f;
            navSurface.minRegionArea = 0.2f;
            navSurface.ignoreNavMeshAgent = true;
            navSurface.ignoreNavMeshObstacle = true;

            WorkSceneNavMeshBootstrap navBootstrap = navObj.AddComponent<WorkSceneNavMeshBootstrap>();
            SerializedObject navBootSo = new SerializedObject(navBootstrap);
            navBootSo.FindProperty("uiController").objectReferenceValue = uiController;
            navBootSo.FindProperty("npcPopulation").objectReferenceValue = npcPopulation;
            navBootSo.FindProperty("demoEmployeeAgent").objectReferenceValue = employeeAgent;
            navBootSo.ApplyModifiedPropertiesWithoutUndo();

            if (hasStoreMap)
            {
                navSurface.BuildNavMesh();
            }

            // Time System & Day-Night Environment (TIME-01 연동: 1일차 낮→밤 변화, 2·3일차 비 날씨 확장 대응)
            GameObject timeRoot = new GameObject("Time System");
            timeRoot.SetActive(false);

            BusinessTimeController timeController = timeRoot.AddComponent<BusinessTimeController>();
            SerializedObject timeSo = new SerializedObject(timeController);
            timeSo.FindProperty("standaloneClock").boolValue = false;
            timeSo.FindProperty("dayDurationSeconds").floatValue = 120f;
            timeSo.FindProperty("openingHour").floatValue = 8f;
            timeSo.FindProperty("closingHour").floatValue = 32f;
            timeSo.ApplyModifiedPropertiesWithoutUndo();

            timeRoot.AddComponent<DayNightPresenter>();
            timeRoot.AddComponent<CelestialBodyPresenter>();

            RainWeatherController rainController = timeRoot.AddComponent<RainWeatherController>();
            rainController.isRain = false;

            TimeSkyExposure skyExposure = timeRoot.AddComponent<TimeSkyExposure>();
            SerializedObject skySo = new SerializedObject(skyExposure);
            if (skySo.FindProperty("cloudDegreesPerGameHour") != null)
            {
                skySo.FindProperty("cloudDegreesPerGameHour").floatValue = 3f;
                skySo.ApplyModifiedPropertiesWithoutUndo();
            }

            TimeEnvironmentController timeEnvironment = timeRoot.AddComponent<TimeEnvironmentController>();
            timeEnvironment.Configure(dirLight, cam);

            Type bridgeType = Type.GetType("UiBusinessTimeBridge, Assembly-CSharp");
            if (bridgeType != null)
            {
                Component bridgeComp = timeRoot.AddComponent(bridgeType);
                SerializedObject bridgeSo = new SerializedObject(bridgeComp);
                SerializedProperty uiProp = bridgeSo.FindProperty("ui");
                SerializedProperty timeProp = bridgeSo.FindProperty("timeSystem");
                if (uiProp != null) uiProp.objectReferenceValue = uiController;
                if (timeProp != null) timeProp.objectReferenceValue = timeController;
                bridgeSo.ApplyModifiedPropertiesWithoutUndo();
            }

            timeRoot.SetActive(true);

            // 4. 물품별 단가·재고·판매량·총매출 원장 매니저 생성 (실물 배치 개수 자동 반영)
            GameObject invObj = new GameObject("Store_InventoryManager");
            invObj.transform.SetParent(stageRoot.transform, false);
            StoreInventoryManager inventoryManager = invObj.AddComponent<StoreInventoryManager>();
            SerializedObject invSo = new SerializedObject(inventoryManager);
            invSo.FindProperty("uiController").objectReferenceValue = uiController;
            invSo.FindProperty("npcPopulation").objectReferenceValue = npcPopulation;
            if (spawnedItemCounts != null && spawnedItemCounts.Count > 0)
            {
                SerializedProperty seedsProp = invSo.FindProperty("initialStockSeeds");
                seedsProp.arraySize = spawnedItemCounts.Count;
                int idx = 0;
                foreach (KeyValuePair<string, int> kv in spawnedItemCounts)
                {
                    SerializedProperty elem = seedsProp.GetArrayElementAtIndex(idx++);
                    elem.FindPropertyRelative("itemId").stringValue = kv.Key;
                    elem.FindPropertyRelative("initialStock").intValue = kv.Value;
                }
            }
            invSo.ApplyModifiedPropertiesWithoutUndo();

            SerializedObject uiCtrlSo = new SerializedObject(uiController);
            uiCtrlSo.FindProperty("worldStatusPresenter").objectReferenceValue = worldPresenter;
            if (uiCtrlSo.FindProperty("inventoryManager") != null)
            {
                uiCtrlSo.FindProperty("inventoryManager").objectReferenceValue = inventoryManager;
            }
            if (cursorLockAdapter != null && uiCtrlSo.FindProperty("externalCursorLockGateComponent") != null)
            {
                uiCtrlSo.FindProperty("externalCursorLockGateComponent").objectReferenceValue = cursorLockAdapter;
            }
            if (uiCtrlSo.FindProperty("businessTimeController") != null)
            {
                uiCtrlSo.FindProperty("businessTimeController").objectReferenceValue = timeController;
            }
            if (uiCtrlSo.FindProperty("timeEnvironmentController") != null)
            {
                uiCtrlSo.FindProperty("timeEnvironmentController").objectReferenceValue = timeEnvironment;
            }
            uiCtrlSo.ApplyModifiedPropertiesWithoutUndo();

            // 5. 게임 시작(로비·채용) 제3자 야외 조망 카메라(편의점 외관 + 도로 + 쭈그려 담배 피우는 캐릭터) + 설정 마우스 감도 + 일차 정산 3D 포스기 스튜디오
            if (hasStoreMap)
            {
                GameObject lobbyCamObj = new GameObject("LobbyOverviewCamera");
                Camera lobbyCam = lobbyCamObj.AddComponent<Camera>();
                lobbyCam.clearFlags = CameraClearFlags.Skybox;
                lobbyCam.backgroundColor = new Color(0.14f, 0.18f, 0.24f, 1f);
                lobbyCam.fieldOfView = 46f;
                lobbyCam.nearClipPlane = 0.08f;
                lobbyCam.farClipPlane = 1000f;
                lobbyCam.depth = 1f;

                WorkSceneCameraAndSensitivityController camSensCtrl = lobbyCamObj.AddComponent<WorkSceneCameraAndSensitivityController>();
                SerializedObject camSensSo = new SerializedObject(camSensCtrl);
                camSensSo.FindProperty("uiController").objectReferenceValue = uiController;
                camSensSo.FindProperty("playerRig").objectReferenceValue = rigCtrl;
                camSensSo.FindProperty("playerFirstPersonCamera").objectReferenceValue = cam;
                camSensSo.FindProperty("lobbyOverviewCamera").objectReferenceValue = lobbyCam;
                camSensSo.FindProperty("playerVisualRenderer").objectReferenceValue = playerVisRenderer;
                camSensSo.FindProperty("timeEnvironment").objectReferenceValue = timeEnvironment;
                camSensSo.FindProperty("sunLight").objectReferenceValue = dirLight;
                camSensSo.ApplyModifiedPropertiesWithoutUndo();

                BuildOrRefreshExteriorLobbyStage(storeMapRoot, stageRoot.transform, lobbyCam, camSensCtrl, uiFont);

                BuildCounterManualInteractable(stageRoot.transform, uiController, cam, uiFont, paperFont, whiteSprite);
                BuildCounterPosAndMonitor(storeMapRoot, stageRoot.transform, uiController, uiFont, whiteSprite);
                Transform posMonitorRoot = stageRoot.transform.Find("Counter_PosMonitorRoot");
                Transform cashRegisterTr = posMonitorRoot != null ? posMonitorRoot.Find("Counter_CashRegister") : null;
                ConfigureEmployeeSkeletonVisualAndAnimation(npcRoot, cashRegisterTr != null ? cashRegisterTr.gameObject : null);
                BuildPosSettlementStage(storeMapRoot, uiController);
                BuildVoiceAndLlmIntegration(storeMapRoot, uiController, timeController, employeeMovement, npcPopulation);
            }
            else
            {
                ConfigureEmployeeSkeletonVisualAndAnimation(npcRoot, null);
            }

            // Demo driver (실제 VoiceMovementIntegration이 활성일 때는 F6~F8 유틸 단축키 + 마이크 설정 동기화만 수행)
            GameObject demoObj = new GameObject("UI_PrototypeDemo");
            UiPrototypeDemoDriver driver = demoObj.AddComponent<UiPrototypeDemoDriver>();
            SerializedObject driverSo = new SerializedObject(driver);
            driverSo.FindProperty("uiController").objectReferenceValue = uiController;
            driverSo.FindProperty("demoEmployeeTransform").objectReferenceValue = npcRoot.transform;
            driverSo.FindProperty("counterTarget").objectReferenceValue = counterTarget;
            driverSo.FindProperty("shelfTarget").objectReferenceValue = shelfTarget;
            driverSo.FindProperty("restTarget").objectReferenceValue = restTarget;
            driverSo.ApplyModifiedPropertiesWithoutUndo();

            Canvas demoHintCanvas = demoObj.AddComponent<Canvas>();
            demoHintCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            demoHintCanvas.sortingOrder = 49;
            CanvasScaler hintScaler = demoObj.AddComponent<CanvasScaler>();
            hintScaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            hintScaler.referenceResolution = new Vector2(1920f, 1080f);
            hintScaler.matchWidthOrHeight = 0.5f;

            GameObject hintBox = CreatePostItNoteCard(
                "DemoShortcutGuide",
                demoObj.transform,
                _smoothRectSprite != null ? _smoothRectSprite : whiteSprite,
                new Vector2(1f, 0f),
                new Vector2(1f, 0f),
                new Vector2(1f, 0f),
                new Vector2(-18f, 18f),
                new Vector2(426f, 286f),
                tiltDegrees: -1.8f,
                tintColor: new Color(1f, 0.99f, 0.96f, 1f),
                out Transform hintContent,
                topPad: 56f,
                bottomPad: 38f,
                sidePad: 46f,
                contentSupersample: 2f);
            hintBox.GetComponent<Image>().raycastTarget = false;

            Text hintTxt = CreatePaperText(
                "ShortcutText",
                hintContent,
                paperFont,
                "[조작 가이드 · 음성/LLM 연동]\n" +
                "• WASD : 이동 · E : 포스기 결제 / 메뉴얼\n" +
                "• R(홀드)/V : 실제 음성 지시 · Tab : 명령창\n" +
                "• M : 매장 지도 · G : 상태창 · H : 대화기록\n" +
                "• 좌클릭 : 이동 위치 지정 · P/Esc : 정지\n" +
                "• F6 : 정산 · F7 : +4시간 · F8 : 비 날씨",
                32,
                FontStyle.Normal,
                new Color(0.16f, 0.14f, 0.12f, 1f),
                TextAnchor.UpperLeft);
            hintTxt.lineSpacing = 1.28f;
            hintTxt.raycastTarget = false;
            StretchFull(hintTxt.rectTransform);

            EditorSceneManager.SaveScene(scene, WorkScenePath);
        }

        private static void BuildCounterManualInteractable(
            Transform stageRoot,
            StoreUiSessionController uiController,
            Camera playerCamera,
            Font uiFont,
            Font paperFont,
            Sprite whiteSprite)
        {
            // 1. 공용 계산대 상판(y = 1.04) 옆에 올려둔 점장 설명서 오브젝트 (BooksEssentials 오픈북 에셋 우선 사용)
            GameObject manualCube = new GameObject("Counter_ManualCube");
            manualCube.transform.SetParent(stageRoot, false);
            manualCube.transform.position = UnifiedManualPos;
            manualCube.transform.localScale = Vector3.one;
            manualCube.transform.localEulerAngles = UnifiedManualEuler;

            BoxCollider manualBox = manualCube.AddComponent<BoxCollider>();
            manualBox.center = new Vector3(0f, 0.035f, 0f);
            manualBox.size = new Vector3(0.34f, 0.085f, 0.24f);

            ConfigureCounterManualBookVisual(manualCube);

            // 2. 상호작용 안내 프롬프트 + 설명서 모달 UI (sortingOrder 65)
            GameObject canvasObj = new GameObject("ManualInteractCanvas");
            Canvas canvas = canvasObj.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 65;
            CanvasScaler scaler = canvasObj.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            canvasObj.AddComponent<GraphicRaycaster>();

            // 2-A. 조준 시 하단 중앙에 뜨는 [E] 안내 배지
            GameObject promptObj = CreatePanel("ManualPromptBadge", canvasObj.transform, new Color(0.08f, 0.12f, 0.19f, 0.92f), whiteSprite);
            promptObj.GetComponent<Image>().raycastTarget = false;
            SetRect(promptObj.GetComponent<RectTransform>(), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 178f), new Vector2(410f, 50f));

            GameObject promptInner = new GameObject("PromptContent", typeof(RectTransform));
            promptInner.transform.SetParent(promptObj.transform, false);
            RectTransform promptInnerRt = promptInner.GetComponent<RectTransform>();
            promptInnerRt.anchorMin = new Vector2(0.5f, 0.5f);
            promptInnerRt.anchorMax = new Vector2(0.5f, 0.5f);
            promptInnerRt.pivot = new Vector2(0.5f, 0.5f);
            promptInnerRt.sizeDelta = new Vector2(820f, 100f);
            promptInnerRt.localScale = new Vector3(0.5f, 0.5f, 1f);

            Text promptTxt = CreatePaperText("PromptText", promptInner.transform, uiFont, "[E]  편의점 점장 메뉴얼 보기", 38, FontStyle.Normal, new Color(1f, 0.95f, 0.72f, 1f), TextAnchor.MiddleCenter);
            StretchFull(promptTxt.rectTransform);
            promptObj.SetActive(false);

            // 2-B. E 키 상호작용 시 열리는 점장 운영 설명서 모달
            GameObject dimBg = CreateFlatRect("StoreManualOverlay", canvasObj.transform, new Color(0.02f, 0.04f, 0.08f, 0.68f), whiteSprite);
            StretchFull(dimBg.GetComponent<RectTransform>());

            Sprite smoothSprite = _smoothRectSprite != null ? _smoothRectSprite : whiteSprite;
            GameObject manualBorder = CreateFlatRect("ManualPaperBorder", dimBg.transform, new Color(0.32f, 0.26f, 0.20f, 0.95f), smoothSprite);
            SetRect(manualBorder.GetComponent<RectTransform>(), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 12f), new Vector2(880f, 720f));

            GameObject manualCard = CreateFlatRect("ManualPaperCard", manualBorder.transform, new Color(0.98f, 0.96f, 0.89f, 1f), smoothSprite);
            SetRect(manualCard.GetComponent<RectTransform>(), Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(-10f, -10f));

            // 2x 슈퍼샘플링 콘텐츠 영역
            GameObject manualContent = new GameObject("ManualContent", typeof(RectTransform));
            manualContent.transform.SetParent(manualCard.transform, false);
            RectTransform mcRt = manualContent.GetComponent<RectTransform>();
            mcRt.anchorMin = new Vector2(0.5f, 0.5f);
            mcRt.anchorMax = new Vector2(0.5f, 0.5f);
            mcRt.pivot = new Vector2(0.5f, 0.5f);
            mcRt.sizeDelta = new Vector2(1620f, 1320f);
            mcRt.localScale = new Vector3(0.5f, 0.5f, 1f);

            Color inkPrimary = new Color(0.14f, 0.13f, 0.11f, 1f);
            Color inkAccent = new Color(0.11f, 0.44f, 0.38f, 1f);
            Color inkRule = new Color(0.24f, 0.21f, 0.17f, 0.35f);

            Text titleTxt = CreatePaperText("ManualTitle", manualContent.transform, paperFont, "편의점 점장 운영 메뉴얼", 72, FontStyle.Normal, inkPrimary, TextAnchor.MiddleLeft);
            SetRect(titleTxt.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, 1f), new Vector2(0f, -8f), new Vector2(-340f, 92f));

            Button closeBtn = CreatePaperButton(
                "CloseManualButton",
                manualContent.transform,
                uiFont,
                smoothSprite,
                "닫기  [E / Esc]",
                36,
                new Color(0.16f, 0.44f, 0.39f, 1f),
                Color.white,
                inkRule,
                FontStyle.Normal,
                borderInset: 4f);
            SetRect(closeBtn.GetComponent<RectTransform>(), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(0f, -14f), new Vector2(290f, 76f));

            CreatePaperRule("ManualHeaderRule", manualContent.transform, smoothSprite, -112f, 6f, inkRule);

            string manualBody =
                "1. 매장 이동 및 시점 조작\n" +
                "   • WASD : 편의점 내부 자유 이동 (계산대 왼쪽 통로로 출입 가능)\n" +
                "   • 마우스 이동 : 1인칭 시점 회전  /  E 키 : 계산대 메뉴얼 열기·닫기\n\n" +
                "2. 알바생 업무 지시 방법\n" +
                "   • R 키(누른 채 말하기) 또는 V 키 : 마이크로 알바생에게 직접 음성 지시\n" +
                "   • Tab 키 : 보조 텍스트 명령창 열기 (계산·진열·휴식 지시 가능)\n\n" +
                "3. 알바생 감정 · 스트레스 관리\n" +
                "   • 스트레스 0~39 (안정) / 40~69 (불만) / 70~99 (분노·업무 거부 위험)\n" +
                "   • 스트레스 100 도달 시 알바생이 즉시 퇴사하며 게임이 종료됩니다.\n" +
                "   • 부드러운 말투로 칭찬하거나 '잠깐 쉬어' 지시로 스트레스를 낮추세요.\n\n" +
                "4. 영업 목표 및 시연 단축키\n" +
                "   • 영업 시간(08:00 ~ 익일 08:00) 동안 목표 매출을 달성해 정산에 통과하세요.\n" +
                "   • F1~F5 : 음성·오류·스트레스 시뮬 / F6 : 즉시 마감 / F7 : +4시간 / F8 : 비 토글";

            Text bodyTxt = CreatePaperText("ManualBodyText", manualContent.transform, uiFont, manualBody, 33, FontStyle.Normal, inkPrimary, TextAnchor.UpperLeft);
            bodyTxt.lineSpacing = 1.20f;
            SetRect(bodyTxt.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -138f), new Vector2(0f, 1050f));

            Text footerTxt = CreatePaperText("ManualFooterText", manualContent.transform, paperFont, "※ 카운터 위 운영 메뉴얼 책을 화면 중앙 포인터로 조준하고 [E]를 누르면 언제든 다시 확인할 수 있습니다.", 32, FontStyle.Normal, inkAccent, TextAnchor.MiddleCenter);
            SetRect(footerTxt.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 14f), new Vector2(0f, 60f));

            dimBg.SetActive(false);

            // 3. 큐브에 상호작용 컴포넌트 부착 및 연결
            StoreCounterManualInteractable interactable = manualCube.AddComponent<StoreCounterManualInteractable>();
            SerializedObject interSo = new SerializedObject(interactable);
            interSo.FindProperty("uiController").objectReferenceValue = uiController;
            interSo.FindProperty("playerCamera").objectReferenceValue = playerCamera;
            interSo.FindProperty("promptRoot").objectReferenceValue = promptObj;
            interSo.FindProperty("manualPanelRoot").objectReferenceValue = dimBg;
            interSo.FindProperty("closeButton").objectReferenceValue = closeBtn;
            interSo.ApplyModifiedPropertiesWithoutUndo();
        }

        private static GameObject LoadPrefabByPathOrGuid(string assetPath, string guid)
        {
            if (!string.IsNullOrEmpty(assetPath))
            {
                GameObject byPath = AssetDatabase.LoadAssetAtPath<GameObject>(assetPath);
                if (byPath != null)
                {
                    return byPath;
                }
            }

            if (!string.IsNullOrEmpty(guid))
            {
                string resolvedPath = AssetDatabase.GUIDToAssetPath(guid);
                if (!string.IsNullOrEmpty(resolvedPath))
                {
                    GameObject byGuid = AssetDatabase.LoadAssetAtPath<GameObject>(resolvedPath);
                    if (byGuid != null)
                    {
                        return byGuid;
                    }
                }
            }

            return null;
        }

        private static void BuildCounterPosAndMonitor(
            GameObject storeMapRoot,
            Transform stageRoot,
            StoreUiSessionController uiController,
            Font uiFont,
            Sprite whiteSprite)
        {
            // 1. 기존 맵의 임시 큐브 포스기(Register_Base*, Register_Screen*)를 하위 계층 전체에서 찾아 숨긴다.
            if (storeMapRoot != null)
            {
                Transform[] descendants = storeMapRoot.GetComponentsInChildren<Transform>(true);
                for (int i = 0; i < descendants.Length; i++)
                {
                    Transform tr = descendants[i];
                    if (tr == null) continue;
                    if (tr.name.StartsWith("Register_Base", StringComparison.Ordinal) ||
                        tr.name.StartsWith("Register_Screen", StringComparison.Ordinal))
                    {
                        tr.gameObject.SetActive(false);
                    }
                }
            }

            GameObject monitorPrefab = LoadPrefabByPathOrGuid(CounterMonitorPrefabPath, CounterMonitorPrefabGuid);
            GameObject cashRegisterPrefab = LoadPrefabByPathOrGuid(CounterCashRegisterPrefabPath, CounterCashRegisterPrefabGuid);

            GameObject posMonitorRoot = new GameObject("Counter_PosMonitorRoot");
            posMonitorRoot.transform.SetParent(stageRoot, false);

            // 2. 공용 단일 계산대(민수 계산대, Checkout_1 상판 y = 1.04) 위에 모니터와 포스기 배치
            GameObject mainMonitor;
            if (monitorPrefab != null)
            {
                mainMonitor = (GameObject)PrefabUtility.InstantiatePrefab(monitorPrefab, posMonitorRoot.transform);
            }
            else
            {
                mainMonitor = GameObject.CreatePrimitive(PrimitiveType.Cube);
                mainMonitor.transform.SetParent(posMonitorRoot.transform, false);
            }
            mainMonitor.name = "Counter_Monitor";
            mainMonitor.transform.position = UnifiedMonitorPos;
            mainMonitor.transform.rotation = Quaternion.Euler(UnifiedMonitorEuler);
            mainMonitor.transform.localScale = Vector3.one;
            ConvenienceStoreProductPopulator.EnsureUrpMaterialsOnRenderers(mainMonitor);

            if (cashRegisterPrefab != null)
            {
                GameObject mainCashReg = (GameObject)PrefabUtility.InstantiatePrefab(cashRegisterPrefab, posMonitorRoot.transform);
                mainCashReg.name = "Counter_CashRegister";
                mainCashReg.transform.position = UnifiedRegisterPos;
                mainCashReg.transform.rotation = Quaternion.Euler(UnifiedRegisterEuler);
                mainCashReg.transform.localScale = Vector3.one;
                ConvenienceStoreProductPopulator.EnsureUrpMaterialsOnRenderers(mainCashReg);
            }

            // 4. 승재 모니터(Monitor 2) 전면 스크린 베젤(0.3427m x 0.2775m, z=+0.0293)에 맞춘 World-Space Canvas 부착
            GameObject screenCanvasObj = new GameObject("CounterMonitorScreenCanvas", typeof(RectTransform));
            screenCanvasObj.transform.SetParent(mainMonitor.transform, false);

            Canvas screenCanvas = screenCanvasObj.AddComponent<Canvas>();
            screenCanvas.renderMode = RenderMode.WorldSpace;
            screenCanvas.sortingOrder = 10;

            CanvasScaler screenScaler = screenCanvasObj.AddComponent<CanvasScaler>();
            screenScaler.dynamicPixelsPerUnit = 2f;

            RectTransform screenRt = screenCanvasObj.GetComponent<RectTransform>();
            screenRt.anchorMin = new Vector2(0.5f, 0.5f);
            screenRt.anchorMax = new Vector2(0.5f, 0.5f);
            screenRt.pivot = new Vector2(0.5f, 0.5f);
            screenRt.localPosition = new Vector3(0f, 0.2229f, 0.0322f);
            screenRt.localRotation = Quaternion.Euler(0f, 180f, 0f);
            screenRt.sizeDelta = new Vector2(1072f, 860f);
            screenRt.localScale = new Vector3(0.000314f, 0.000314f, 0.000314f);

            Sprite smoothSprite = _smoothRectSprite != null ? _smoothRectSprite : whiteSprite;

            GameObject screenBg = CreateFlatRect("MonitorScreenBg", screenCanvasObj.transform, new Color(0.05f, 0.08f, 0.13f, 0.98f), whiteSprite);
            StretchFull(screenBg.GetComponent<RectTransform>());

            // 상단 헤더 바 (POS 영업 현황 + 일차 표시)
            GameObject headerBar = CreateFlatRect("MonitorHeaderBar", screenBg.transform, new Color(0.08f, 0.22f, 0.28f, 1f), whiteSprite);
            SetRect(headerBar.GetComponent<RectTransform>(), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), Vector2.zero, new Vector2(0f, 112f));

            Text titleLabel = CreatePaperText(
                "MonitorTitleLabel",
                headerBar.transform,
                uiFont,
                "POS 영업 현황 모니터",
                36,
                FontStyle.Bold,
                new Color(0.76f, 0.94f, 0.98f, 1f),
                TextAnchor.MiddleLeft);
            SetRect(titleLabel.rectTransform, new Vector2(0f, 0f), new Vector2(0.55f, 1f), new Vector2(0f, 0.5f), new Vector2(32f, 0f), Vector2.zero);

            Text monitorDayText = CreatePaperText(
                "MonitorDayLabelText",
                headerBar.transform,
                uiFont,
                "1일차 영업 중",
                42,
                FontStyle.Bold,
                new Color(0.24f, 0.98f, 0.84f, 1f),
                TextAnchor.MiddleRight);
            SetRect(monitorDayText.rectTransform, new Vector2(0.45f, 0f), new Vector2(1f, 1f), new Vector2(1f, 0.5f), new Vector2(-32f, 0f), Vector2.zero);

            // 중앙 카드 1: 현재 시각 · 남은 영업 시간
            GameObject timeCard = CreateFlatRect("MonitorTimeCard", screenBg.transform, new Color(0.09f, 0.15f, 0.23f, 0.96f), smoothSprite);
            SetRect(timeCard.GetComponent<RectTransform>(), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -138f), new Vector2(1012f, 330f));

            Text timeCaption = CreatePaperText(
                "TimeCardCaption",
                timeCard.transform,
                uiFont,
                "매장 영업 시각",
                36,
                FontStyle.Normal,
                new Color(0.64f, 0.80f, 0.94f, 1f),
                TextAnchor.MiddleCenter);
            SetRect(timeCaption.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -22f), new Vector2(-40f, 62f));

            Text monitorTimerText = CreatePaperText(
                "MonitorTimerText",
                timeCard.transform,
                uiFont,
                "현재 시간 : 08:00",
                78,
                FontStyle.Bold,
                Color.white,
                TextAnchor.MiddleCenter);
            SetRect(monitorTimerText.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(0.5f, 0.5f), new Vector2(0f, -30f), new Vector2(-32f, -74f));

            // 하단 카드 2: 실시간 매출 (현재 잔액 / 목표 매출)
            GameObject revenueCard = CreateFlatRect("MonitorRevenueCard", screenBg.transform, new Color(0.09f, 0.15f, 0.23f, 0.96f), smoothSprite);
            SetRect(revenueCard.GetComponent<RectTransform>(), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -496f), new Vector2(1012f, 336f));

            Text revenueCaption = CreatePaperText(
                "RevenueCardCaption",
                revenueCard.transform,
                uiFont,
                "보유 자산 50,000원  /  목표 자산 80,000원",
                34,
                FontStyle.Normal,
                new Color(0.64f, 0.80f, 0.94f, 1f),
                TextAnchor.MiddleCenter);
            SetRect(revenueCaption.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -22f), new Vector2(-40f, 62f));

            Text monitorBalanceText = CreatePaperText(
                "MonitorBalanceText",
                revenueCard.transform,
                uiFont,
                "오늘 매출 : 0원  (0개 결제)",
                62,
                FontStyle.Bold,
                new Color(1f, 0.86f, 0.32f, 1f),
                TextAnchor.MiddleCenter);
            SetRect(monitorBalanceText.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(0.5f, 0.5f), new Vector2(0f, -30f), new Vector2(-32f, -74f));

            // 5. InGameHudPresenter에 3D 모니터 텍스트 직렬화 바인딩
            InGameHudPresenter hudPresenter = uiController != null
                ? uiController.GetComponentInChildren<InGameHudPresenter>(true)
                : null;
            if (hudPresenter != null)
            {
                hudPresenter.BindCounterMonitorTexts(monitorDayText, monitorTimerText, monitorBalanceText);
                SerializedObject hudSo = new SerializedObject(hudPresenter);
                SerializedProperty dayProp = hudSo.FindProperty("counterMonitorDayText");
                SerializedProperty timerProp = hudSo.FindProperty("counterMonitorTimerText");
                SerializedProperty balProp = hudSo.FindProperty("counterMonitorBalanceText");
                if (dayProp != null) dayProp.objectReferenceValue = monitorDayText;
                if (timerProp != null) timerProp.objectReferenceValue = monitorTimerText;
                if (balProp != null) balProp.objectReferenceValue = monitorBalanceText;
                hudSo.ApplyModifiedPropertiesWithoutUndo();
            }
        }

        private static void BuildPosSettlementStage(GameObject storeMapRoot, StoreUiSessionController uiController)
        {
            // 매장 아래 검은 공간(y = -60)에 일차 정산 전용 3D 포스기 스튜디오 구성
            GameObject controllerObj = new GameObject("PosSettlementStage");
            controllerObj.transform.position = new Vector3(0f, -60f, 0f);

            GameObject posCamObj = new GameObject("PosSettlementCamera");
            posCamObj.transform.SetParent(controllerObj.transform, false);
            posCamObj.transform.localPosition = Vector3.zero;
            posCamObj.transform.localRotation = Quaternion.identity;

            Camera posCam = posCamObj.AddComponent<Camera>();
            posCam.clearFlags = CameraClearFlags.SolidColor;
            posCam.backgroundColor = new Color(0.02f, 0.025f, 0.04f, 1f);
            posCam.fieldOfView = 36f;
            posCam.nearClipPlane = 0.05f;
            posCam.farClipPlane = 20f;
            posCam.depth = 5f;
            posCam.enabled = false;

            GameObject stageVisualRoot = new GameObject("PosStageVisualRoot");
            stageVisualRoot.transform.SetParent(controllerObj.transform, false);

            // 스튜디오 전용 조명 (범위를 좁혀 위쪽 편의점 맵에는 영향을 주지 않음)
            GameObject keyLightObj = new GameObject("PosStudioKeyLight");
            keyLightObj.transform.SetParent(stageVisualRoot.transform, false);
            keyLightObj.transform.localPosition = new Vector3(1.1f, 1.4f, 0.9f);
            Light keyLight = keyLightObj.AddComponent<Light>();
            keyLight.type = LightType.Point;
            keyLight.range = 8f;
            keyLight.intensity = 6.5f;
            keyLight.color = new Color(1f, 0.97f, 0.92f, 1f);

            GameObject rimLightObj = new GameObject("PosStudioRimLight");
            rimLightObj.transform.SetParent(stageVisualRoot.transform, false);
            rimLightObj.transform.localPosition = new Vector3(-1.4f, 0.9f, 2.8f);
            Light rimLight = rimLightObj.AddComponent<Light>();
            rimLight.type = LightType.Point;
            rimLight.range = 7f;
            rimLight.intensity = 4.2f;
            rimLight.color = new Color(0.55f, 0.88f, 0.98f, 1f);

            // 포스기 피벗 (중앙 대기 -> 클릭 시 좌측 이동)
            GameObject posPivot = new GameObject("PosMachinePivot");
            posPivot.transform.SetParent(stageVisualRoot.transform, false);
            posPivot.transform.localPosition = new Vector3(0f, -0.35f, 1.95f);
            posPivot.transform.localRotation = Quaternion.Euler(12f, 165f, 0f);
            posPivot.transform.localScale = Vector3.one * 1.55f;

            // 실제 편의점 맵의 Checkout_2 포스기(Register_Base, Register_Screen) 머티리얼과 형태를 그대로 복제
            Transform checkout2 = storeMapRoot != null ? storeMapRoot.transform.Find("Checkout_2") : null;
            Transform srcRegBase = checkout2 != null ? checkout2.Find("Register_Base") : null;
            Transform srcRegScreen = checkout2 != null ? checkout2.Find("Register_Screen") : null;
            Transform srcCounterTop = checkout2 != null ? checkout2.Find("Counter_Top") : null;

            Material darkMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/_Project/LeeSeungJae/Assets/ConvenienceStoreMaterials/Dark.mat");
            Material screenMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/_Project/LeeSeungJae/Assets/ConvenienceStoreMaterials/Screen.mat");
            Material whiteMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/_Project/LeeSeungJae/Assets/ConvenienceStoreMaterials/White.mat");
            Material blackMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/_Project/LeeSeungJae/Assets/ConvenienceStoreMaterials/Black.mat");

            // 하단 포스기 받침대(카운터 상판 + 서랍)
            GameObject baseDesk = GameObject.CreatePrimitive(PrimitiveType.Cube);
            baseDesk.name = "PosCounterPedestal";
            baseDesk.transform.SetParent(posPivot.transform, false);
            baseDesk.transform.localPosition = new Vector3(0f, -0.06f, 0f);
            baseDesk.transform.localScale = new Vector3(0.68f, 0.14f, 0.52f);
            if (srcCounterTop != null && srcCounterTop.GetComponent<Renderer>() != null)
            {
                baseDesk.GetComponent<Renderer>().sharedMaterial = srcCounterTop.GetComponent<Renderer>().sharedMaterial;
            }
            else if (darkMat != null)
            {
                baseDesk.GetComponent<Renderer>().sharedMaterial = darkMat;
            }

            // 포스기 본체 (신규 3D 포스기 에셋 P_RSG_CashRegister 우선 사용, 없을 시 기본 큐브 폴백)
            GameObject cashRegisterPrefab = LoadPrefabByPathOrGuid(CounterCashRegisterPrefabPath, CounterCashRegisterPrefabGuid);
            if (cashRegisterPrefab != null)
            {
                GameObject posModel = (GameObject)PrefabUtility.InstantiatePrefab(cashRegisterPrefab, posPivot.transform);
                posModel.name = "Register_Model";
                posModel.transform.localPosition = new Vector3(0f, 0.01f, 0f);
                posModel.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
                posModel.transform.localScale = Vector3.one;
                ConvenienceStoreProductPopulator.EnsureUrpMaterialsOnRenderers(posModel);
            }
            else
            {
                GameObject regBase;
                if (srcRegBase != null)
                {
                    regBase = Object.Instantiate(srcRegBase.gameObject, posPivot.transform);
                    regBase.name = "Register_Base";
                    regBase.SetActive(true);
                }
                else
                {
                    regBase = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    regBase.name = "Register_Base";
                    regBase.transform.SetParent(posPivot.transform, false);
                    if (darkMat != null) regBase.GetComponent<Renderer>().sharedMaterial = darkMat;
                }
                regBase.transform.localPosition = new Vector3(0f, 0.06f, 0f);
                regBase.transform.localRotation = Quaternion.identity;
                regBase.transform.localScale = new Vector3(0.42f, 0.11f, 0.36f);

                GameObject regScreen;
                if (srcRegScreen != null)
                {
                    regScreen = Object.Instantiate(srcRegScreen.gameObject, posPivot.transform);
                    regScreen.name = "Register_Screen";
                    regScreen.SetActive(true);
                }
                else
                {
                    regScreen = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    regScreen.name = "Register_Screen";
                    regScreen.transform.SetParent(posPivot.transform, false);
                    if (screenMat != null) regScreen.GetComponent<Renderer>().sharedMaterial = screenMat;
                }
                regScreen.transform.localPosition = new Vector3(0f, 0.28f, -0.08f);
                regScreen.transform.localRotation = Quaternion.Euler(-12f, 0f, 0f);
                regScreen.transform.localScale = new Vector3(0.40f, 0.34f, 0.05f);

                GameObject stand = GameObject.CreatePrimitive(PrimitiveType.Cube);
                stand.name = "Register_Stand";
                stand.transform.SetParent(posPivot.transform, false);
                stand.transform.localPosition = new Vector3(0f, 0.14f, -0.07f);
                stand.transform.localScale = new Vector3(0.08f, 0.12f, 0.07f);
                if (blackMat != null) stand.GetComponent<Renderer>().sharedMaterial = blackMat;

                GameObject printerSlot = GameObject.CreatePrimitive(PrimitiveType.Cube);
                printerSlot.name = "ReceiptPrinterSlot";
                printerSlot.transform.SetParent(posPivot.transform, false);
                printerSlot.transform.localPosition = new Vector3(0f, 0.118f, 0.10f);
                printerSlot.transform.localScale = new Vector3(0.20f, 0.02f, 0.06f);
                if (blackMat != null) printerSlot.GetComponent<Renderer>().sharedMaterial = blackMat;
            }

            // 클릭 시 슬롯에서 위로 출력되는 3D 영수증 종이 (BooksEssentials BookPageWriting 에셋 우선 사용)
            GameObject receiptPivot = new GameObject("PosReceiptPaperPivot");
            receiptPivot.transform.SetParent(posPivot.transform, false);
            receiptPivot.transform.localPosition = cashRegisterPrefab != null
                ? new Vector3(0.098f, 0.20f, 0.03f)
                : new Vector3(0f, 0.12f, 0.105f);
            receiptPivot.transform.localRotation = Quaternion.Euler(22f, 0f, 0f);
            receiptPivot.transform.localScale = new Vector3(1f, 0.01f, 1f);

            ConfigurePosReceiptPageVisual(receiptPivot, whiteMat, darkMat);

            receiptPivot.SetActive(false);

            // 클릭 감지용 통합 박스 콜라이더
            BoxCollider hitBox = posPivot.AddComponent<BoxCollider>();
            hitBox.center = new Vector3(0f, 0.16f, 0f);
            hitBox.size = new Vector3(0.72f, 0.58f, 0.56f);

            SettlementPanelPresenter settlementPresenter = uiController != null
                ? uiController.GetComponentInChildren<SettlementPanelPresenter>(true)
                : null;

            PosSettlementStageController stageCtrl = controllerObj.AddComponent<PosSettlementStageController>();
            SerializedObject stageSo = new SerializedObject(stageCtrl);
            stageSo.FindProperty("uiController").objectReferenceValue = uiController;
            stageSo.FindProperty("settlementPanel").objectReferenceValue = settlementPresenter;
            stageSo.FindProperty("posSettlementCamera").objectReferenceValue = posCam;
            stageSo.FindProperty("posStageRoot").objectReferenceValue = stageVisualRoot;
            stageSo.FindProperty("posMachinePivot").objectReferenceValue = posPivot.transform;
            stageSo.FindProperty("receiptPaperStrip").objectReferenceValue = receiptPivot.transform;
            stageSo.ApplyModifiedPropertiesWithoutUndo();

            stageVisualRoot.SetActive(false);
        }

        private static bool HasConvenienceStoreMapScene()
        {
            return File.Exists(ConvenienceStoreMapScenePath) || File.Exists(LegacyConvenienceStoreMapScenePath);
        }

        private static string ResolveConvenienceStoreMapScenePath()
        {
            if (File.Exists(ConvenienceStoreMapScenePath)) return ConvenienceStoreMapScenePath;
            if (File.Exists(FallbackConvenienceStoreMapScenePath)) return FallbackConvenienceStoreMapScenePath;
            if (File.Exists(LegacyConvenienceStoreMapScenePath)) return LegacyConvenienceStoreMapScenePath;
            return null;
        }

        private static void BuildVoiceAndLlmIntegration(
            GameObject storeMapRoot,
            StoreUiSessionController uiController,
            BusinessTimeController timeController,
            EmployeeMovementController employeeMovement,
            NpcPopulationController npcPopulation)
        {
            Type voiceType = Type.GetType("EmployeeVoice.VoiceMovementIntegration, Assembly-CSharp");
            if (voiceType == null || uiController == null || employeeMovement == null)
            {
                Debug.LogWarning("[OpenSourceTeam6.UI] EmployeeVoice.VoiceMovementIntegration 타입을 찾지 못해 음성/LLM 연동을 건너뜁니다.");
                return;
            }

            bool isExpandedMap = storeMapRoot != null && storeMapRoot.transform.Find("Layout_Rebuilt_2026") != null;

            GameObject voiceRoot = new GameObject(VoiceIntegrationRootName);
            GameObject destRoot = new GameObject("VoiceDestinations");
            destRoot.transform.SetParent(voiceRoot.transform, false);

            // 확장 맵(IntegratedConvenienceStore) 또는 기본 맵 좌표에 맞춘 10개 직원 이동 목적지
            Transform snackDest = CreateEmptyWaypoint(destRoot.transform, "Dest_Restock_Snack",
                isExpandedMap ? new Vector3(-3.25f, 0f, 2.60f) : new Vector3(-2.90f, 0f, 0.65f));
            Transform ramenDest = CreateEmptyWaypoint(destRoot.transform, "Dest_Restock_Ramen",
                isExpandedMap ? new Vector3(-0.75f, 0f, 2.60f) : new Vector3(-0.90f, 0f, 0.65f));
            Transform dailyDest = CreateEmptyWaypoint(destRoot.transform, "Dest_Restock_DailyGoods",
                isExpandedMap ? new Vector3(1.75f, 0f, 2.60f) : new Vector3(1.15f, 0f, 0.65f));
            Transform iceCreamDest = CreateEmptyWaypoint(destRoot.transform, "Dest_Restock_IceCream",
                isExpandedMap ? new Vector3(4.20f, 0f, 2.60f) : new Vector3(2.90f, 0f, 0.65f));
            Transform walkInDest = CreateEmptyWaypoint(destRoot.transform, "Dest_Restock_WalkIn",
                isExpandedMap ? new Vector3(-5.55f, 0f, 2.60f) : new Vector3(-5.45f, 0f, 1.50f));
            Transform hotFoodDest = CreateEmptyWaypoint(destRoot.transform, "Dest_Restock_HotFood",
                isExpandedMap ? new Vector3(2.00f, 0f, -1.65f) : new Vector3(1.35f, 0f, -1.55f));
            Transform cleanDest = CreateEmptyWaypoint(destRoot.transform, "Dest_Clean",
                isExpandedMap ? new Vector3(6.35f, 0f, 0.50f) : new Vector3(4.20f, 0f, 0.50f));
            Transform cashierDest = CreateEmptyWaypoint(destRoot.transform, "Dest_Cashier",
                isExpandedMap ? UnifiedEmployeeCashierPos : new Vector3(-3.80f, 0f, -1.55f));

            Component voiceComp = voiceRoot.AddComponent(voiceType);
            SerializedObject voiceSo = new SerializedObject(voiceComp);
            SetObjProp(voiceSo, "existingUi", uiController);
            SetObjProp(voiceSo, "businessTime", timeController);
            SetObjProp(voiceSo, "employee", employeeMovement);
            Collider strikeSurface = FindCheckoutCounterStrikeCollider(storeMapRoot);
            if (strikeSurface != null)
            {
                SetObjProp(voiceSo, "angerStrikeSurface", strikeSurface);
            }
            SetObjProp(voiceSo, "restockDestination", snackDest);
            SetObjProp(voiceSo, "restockSnackDestination", snackDest);
            SetObjProp(voiceSo, "restockRamenDestination", ramenDest);
            SetObjProp(voiceSo, "restockDailyGoodsDestination", dailyDest);
            SetObjProp(voiceSo, "restockIceCreamDestination", iceCreamDest);
            SetObjProp(voiceSo, "restockWalkInDestination", walkInDest);
            SetObjProp(voiceSo, "restockHotFoodDestination", hotFoodDest);
            SetObjProp(voiceSo, "cleanDestination", cleanDest);
            SetObjProp(voiceSo, "paymentDestination", cashierDest);
            SetObjProp(voiceSo, "cashierDestination", cashierDest);

            SerializedProperty gatewayProp = voiceSo.FindProperty("gatewayBaseUrl");
            if (gatewayProp != null && string.IsNullOrWhiteSpace(gatewayProp.stringValue))
            {
                gatewayProp.stringValue = "http://127.0.0.1:5127";
            }

            SerializedProperty whisperPathProp = voiceSo.FindProperty("whisperModelPath");
            if (whisperPathProp != null)
            {
                whisperPathProp.stringValue = WhisperModelAssetPath;
            }

            SerializedProperty whisperGpuProp = voiceSo.FindProperty("enableWhisperGpu");
            if (whisperGpuProp != null)
            {
                whisperGpuProp.boolValue = true;
            }

            GameObject whisperGpuPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(WhisperGpuPrefabPath);
            if (whisperGpuPrefab != null)
            {
                SetObjProp(voiceSo, "whisperGpuPrefab", whisperGpuPrefab);
            }

            voiceSo.ApplyModifiedPropertiesWithoutUndo();

            // 같은 GameObject에 IntegratedNpcSession 부착 (진열 도착 시 StoreInventoryManager 재고 +3 보충 연동)
            Type npcSessionType = Type.GetType("EmployeeVoice.IntegratedNpcSession, Assembly-CSharp");
            if (npcSessionType != null)
            {
                Component npcSession = voiceRoot.AddComponent(npcSessionType);
                SerializedObject sessSo = new SerializedObject(npcSession);
                SetObjProp(sessSo, "ui", uiController);
                SetObjProp(sessSo, "population", npcPopulation);
                sessSo.ApplyModifiedPropertiesWithoutUndo();
            }
        }

        private static void SetObjProp(SerializedObject so, string propName, Object value)
        {
            SerializedProperty prop = so.FindProperty(propName);
            if (prop != null)
            {
                prop.objectReferenceValue = value;
            }
        }

        private static bool TryImportConvenienceStoreMap(
            Scene targetScene,
            out GameObject importedMapRoot,
            out Dictionary<string, int> spawnedItemCounts)
        {
            importedMapRoot = null;
            spawnedItemCounts = null;
            string mapScenePath = ResolveConvenienceStoreMapScenePath();
            if (string.IsNullOrEmpty(mapScenePath))
            {
                return false;
            }

            Scene mapScene = EditorSceneManager.OpenScene(mapScenePath, OpenSceneMode.Additive);
            if (!mapScene.IsValid())
            {
                return false;
            }

            try
            {
                EditorSceneManager.SetActiveScene(targetScene);
                GameObject[] roots = mapScene.GetRootGameObjects();

                // IntegratedConvenienceStore.unity는 루트에 ConvenienceStore_Map을 보유한다.
                for (int i = 0; i < roots.Length; i++)
                {
                    GameObject src = roots[i];
                    if (src != null && src.name == "ConvenienceStore_Map")
                    {
                        GameObject clonedMap = Object.Instantiate(src);
                        clonedMap.name = "ConvenienceStore_Map";
                        SceneManager.MoveGameObjectToScene(clonedMap, targetScene);

                        Transform existingPopulated = clonedMap.transform.Find(ConvenienceStoreProductPopulator.PopulatedMarkerName);
                        bool hasGroupedItems = existingPopulated != null &&
                                               !ConvenienceStoreProductPopulator.NeedsProductShelfRefresh(existingPopulated.gameObject);
                        spawnedItemCounts = hasGroupedItems
                            ? ConvenienceStoreProductPopulator.CollectExistingStockCounts(clonedMap)
                            : ConvenienceStoreProductPopulator.PopulateMap(clonedMap);
                        importedMapRoot = clonedMap;
                        return true;
                    }
                }

                GameObject mapRoot = new GameObject("ConvenienceStore_Map");
                SceneManager.MoveGameObjectToScene(mapRoot, targetScene);

                int importedCount = 0;
                for (int i = 0; i < roots.Length; i++)
                {
                    GameObject src = roots[i];
                    if (src == null || !ConvenienceStoreEnvironmentRoots.Contains(src.name))
                    {
                        continue;
                    }

                    GameObject clone = Object.Instantiate(src);
                    clone.name = src.name;
                    SceneManager.MoveGameObjectToScene(clone, targetScene);
                    clone.transform.SetParent(mapRoot.transform, true);
                    importedCount++;
                }

                if (importedCount > 0)
                {
                    spawnedItemCounts = ConvenienceStoreProductPopulator.PopulateMap(mapRoot);
                    importedMapRoot = mapRoot;
                }

                return importedCount > 0;
            }
            finally
            {
                EditorSceneManager.CloseScene(mapScene, true);
                EditorSceneManager.SetActiveScene(targetScene);
            }
        }

        private static void LoadAnimatedCustomerAssets(
            out GameObject customerPrefab,
            out GameObject pedestrianPrefab,
            out NpcCharacterRoster roster,
            out GameObject productPrefab)
        {
            customerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(AnimatedCustomerPrefabPath)
                             ?? AssetDatabase.LoadAssetAtPath<GameObject>(CustomerCapsulePrefabPath);
            pedestrianPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(AnimatedPedestrianPrefabPath)
                               ?? AssetDatabase.LoadAssetAtPath<GameObject>(PedestrianCapsulePrefabPath);
            roster = AssetDatabase.LoadAssetAtPath<NpcCharacterRoster>(StoreCharacterRosterPath);
            productPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(CustomerProductPrefabPath);
        }

        [MenuItem("OpenSourceTeam6/UI/Sync Unified Shared Counter & Manual")]
        private static void SyncUnifiedSharedCounterOnActiveScene()
        {
            Scene activeScene = SceneManager.GetActiveScene();
            if (!activeScene.IsValid() || activeScene.path != WorkScenePath) return;

            bool sceneModified = false;

            GameObject mainMonitor = GameObject.Find("Counter_Monitor");
            GameObject secondaryMonitor = GameObject.Find("Secondary_Counter_Monitor");
            if (mainMonitor != null && secondaryMonitor != null)
            {
                mainMonitor.SetActive(false);
                sceneModified = true;
            }

            GameObject secondaryRegister = GameObject.Find("Secondary_Counter_CashRegister");
            if (secondaryRegister != null && GameObject.Find("Counter_CashRegister") != null)
            {
                secondaryRegister.SetActive(false);
                sceneModified = true;
            }

            GameObject activeMonitor = secondaryMonitor != null && secondaryMonitor.activeInHierarchy
                ? secondaryMonitor
                : mainMonitor;
            if (activeMonitor != null)
            {
                Quaternion targetRot = Quaternion.Euler(UnifiedMonitorEuler);
                if (Vector3.Distance(activeMonitor.transform.position, UnifiedMonitorPos) > 0.01f ||
                    Quaternion.Angle(activeMonitor.transform.rotation, targetRot) > 1f)
                {
                    activeMonitor.transform.position = UnifiedMonitorPos;
                    activeMonitor.transform.rotation = targetRot;
                    activeMonitor.transform.localScale = Vector3.one;
                    sceneModified = true;
                }
            }

            GameObject mainRegister = GameObject.Find("Counter_CashRegister");
            if (mainRegister != null)
            {
                Quaternion targetRot = Quaternion.Euler(UnifiedRegisterEuler);
                if (Vector3.Distance(mainRegister.transform.position, UnifiedRegisterPos) > 0.01f ||
                    Quaternion.Angle(mainRegister.transform.rotation, targetRot) > 1f)
                {
                    mainRegister.transform.position = UnifiedRegisterPos;
                    mainRegister.transform.rotation = targetRot;
                    mainRegister.transform.localScale = Vector3.one;
                    sceneModified = true;
                }
            }

            GameObject manualCube = GameObject.Find("Counter_ManualCube");
            if (manualCube != null && Vector3.Distance(manualCube.transform.position, UnifiedManualPos) > 0.05f)
            {
                manualCube.transform.position = UnifiedManualPos;
                manualCube.transform.localEulerAngles = UnifiedManualEuler;
                manualCube.transform.localScale = Vector3.one;

                Transform bookModel = manualCube.transform.Find("Counter_ManualBookModel");
                Renderer bookRenderer = bookModel != null ? bookModel.GetComponentInChildren<Renderer>() : null;
                if (bookRenderer != null)
                {
                    float liftY = manualCube.transform.position.y - bookRenderer.bounds.min.y;
                    bookModel.position += new Vector3(0f, liftY, 0f);
                }
                sceneModified = true;
            }

            GameObject playerRig = GameObject.Find("PlayerRig");
            if (playerRig != null && Vector3.Distance(playerRig.transform.position, new Vector3(-3.55f, 0f, -3.08f)) < 0.25f)
            {
                playerRig.transform.position = UnifiedPlayerSpawnPos;
                playerRig.transform.rotation = Quaternion.Euler(UnifiedPlayerSpawnEuler);
                sceneModified = true;
            }

            GameObject targetCounter = GameObject.Find("Target_Counter");
            if (targetCounter != null &&
                (Vector3.Distance(targetCounter.transform.position, new Vector3(-3.80f, 0f, -1.55f)) < 0.25f ||
                 Vector3.Distance(targetCounter.transform.position, new Vector3(-6.00f, 0f, -1.40f)) < 0.25f))
            {
                targetCounter.transform.position = UnifiedEmployeeCashierPos;
                sceneModified = true;
            }

            NpcPopulationController population = Object.FindAnyObjectByType<NpcPopulationController>(FindObjectsInactive.Include);
            if (population != null)
            {
                Transform checkoutWp = population.transform.Find("Customer_Checkout");
                if (checkoutWp == null || Vector3.Distance(checkoutWp.position, UnifiedCheckoutPos) > 0.05f)
                {
                    SyncUnifiedCheckoutWaypoints(population.transform, out Transform lookWp, out Transform itemSpotWp);
                    SerializedObject popSo = new SerializedObject(population);
                    SetObjProp(popSo, "checkoutLookTarget", lookWp);
                    SetObjProp(popSo, "checkoutItemSpot", itemSpotWp);
                    popSo.ApplyModifiedPropertiesWithoutUndo();
                    EditorUtility.SetDirty(population);
                    sceneModified = true;
                }
            }

            if (sceneModified)
            {
                EditorSceneManager.MarkSceneDirty(activeScene);
                EditorSceneManager.SaveScene(activeScene);
                AssetDatabase.SaveAssets();
                Debug.Log("[OpenSourceTeam6.UI] 공용 계산대(민수 계산대 통일) 및 설명서 위치 동기화 완료!");
            }
        }

        [MenuItem("OpenSourceTeam6/UI/Sync Animated Customer NPCs (118종)")]
        private static void SyncAnimatedCustomerNpcSystemOnActiveScene()
        {
            Scene activeScene = SceneManager.GetActiveScene();
            if (!activeScene.IsValid() || activeScene.path != WorkScenePath) return;

            NpcPopulationController population = Object.FindAnyObjectByType<NpcPopulationController>(FindObjectsInactive.Include);
            if (population == null) return;

            LoadAnimatedCustomerAssets(
                out GameObject customerPrefab,
                out GameObject pedestrianPrefab,
                out NpcCharacterRoster roster,
                out GameObject productPrefab);
            if (customerPrefab == null || pedestrianPrefab == null || roster == null) return;

            GameObject storeMapRoot = GameObject.Find("ConvenienceStore_Map");
            GameObject employeeObj = GameObject.Find("Demo_Employee_NPC");
            GameObject playerObj = GameObject.Find("PlayerRig");

            SerializedObject checkSo = new SerializedObject(population);
            SerializedProperty waypointsProp = checkSo.FindProperty("browsingWaypoints");
            bool missingWaypoints = waypointsProp == null || waypointsProp.arraySize < 4;
            if (!missingWaypoints)
            {
                for (int i = 0; i < 4; i++)
                {
                    if (waypointsProp.GetArrayElementAtIndex(i).objectReferenceValue == null)
                    {
                        missingWaypoints = true;
                        break;
                    }
                }
            }

            SerializedProperty queueSlotsProp = checkSo.FindProperty("queueSlots");
            SerializedProperty dayPopProp = checkSo.FindProperty("dayPopulations");
            int day1Customers = dayPopProp != null && dayPopProp.arraySize > 0
                ? dayPopProp.GetArrayElementAtIndex(0).FindPropertyRelative("customers")?.intValue ?? 0
                : 0;

            bool needsSync =
                checkSo.FindProperty("customerPrefab")?.objectReferenceValue != customerPrefab ||
                checkSo.FindProperty("pedestrianPrefab")?.objectReferenceValue != pedestrianPrefab ||
                checkSo.FindProperty("characterRoster")?.objectReferenceValue != roster ||
                missingWaypoints ||
                queueSlotsProp == null ||
                queueSlotsProp.arraySize < UnifiedCheckoutQueueSlotCount ||
                day1Customers < 4 ||
                checkSo.FindProperty("checkoutLookTarget")?.objectReferenceValue == null ||
                checkSo.FindProperty("checkoutItemSpot")?.objectReferenceValue == null ||
                (employeeObj != null && checkSo.FindProperty("employeeQuestionTarget")?.objectReferenceValue == null) ||
                (playerObj != null && checkSo.FindProperty("playerQuestionTarget")?.objectReferenceValue == null);

            if (!needsSync) return;

            ConfigureCustomerNpcSystem(population, storeMapRoot, customerPrefab, pedestrianPrefab, roster, productPrefab);
            EditorUtility.SetDirty(population);
            EditorSceneManager.MarkSceneDirty(activeScene);
            EditorSceneManager.SaveScene(activeScene);
            AssetDatabase.SaveAssets();
            Debug.Log($"[OpenSourceTeam6.UI] 118종 Polyperfect 캐릭터 로스터({roster.Count}종) 및 손님/행인 애니메이션 씬 동기화 완료!");
        }

        [MenuItem("OpenSourceTeam6/UI/Sync Employee Skeleton Model & Animations")]
        private static void SyncAnimatedEmployeeSkeletonOnActiveScene()
        {
            Scene activeScene = SceneManager.GetActiveScene();
            if (!activeScene.IsValid() || activeScene.path != WorkScenePath) return;

            GameObject npcRoot = GameObject.Find("Demo_Employee_NPC");
            if (npcRoot == null) return;

            GameObject storeMapRoot = GameObject.Find("ConvenienceStore_Map");
            GameObject cashRegisterObj = GameObject.Find("Counter_CashRegister");
            GameObject voiceRoot = GameObject.Find(VoiceIntegrationRootName);

            RuntimeAnimatorController storeController = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(StoreCharacterControllerPath);
            GameObject skeletonPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(EmployeeSkeletonPrefabPath);
            if (storeController == null || skeletonPrefab == null) return;

            bool needsSync = false;

            Transform visualRoot = npcRoot.transform.Find("EmployeeVisualRoot");
            Animator skelAnim = visualRoot != null ? visualRoot.GetComponentInChildren<Animator>(true) : null;
            if (visualRoot == null ||
                skelAnim == null ||
                skelAnim.runtimeAnimatorController != storeController ||
                !skelAnim.gameObject.name.StartsWith(skeletonPrefab.name, StringComparison.Ordinal) ||
                skelAnim.GetComponent<NpcCharacterAnimation>() == null ||
                HasActiveImportedSkeletonBehaviours(visualRoot.gameObject))
            {
                needsSync = true;
            }

            Transform capsuleTr = npcRoot.transform.Find("EmployeeVisualCapsule");
            Renderer capsuleRenderer = capsuleTr != null ? capsuleTr.GetComponent<Renderer>() : null;
            if (capsuleRenderer != null && capsuleRenderer.enabled)
            {
                needsSync = true;
            }

            NpcEmployeeAnimation empAnim = npcRoot.GetComponent<NpcEmployeeAnimation>();
            if (empAnim == null)
            {
                needsSync = true;
            }
            else
            {
                SerializedObject empCheckSo = new SerializedObject(empAnim);
                if (empCheckSo.FindProperty("presenter")?.objectReferenceValue == null ||
                    empCheckSo.FindProperty("characterRoster")?.objectReferenceValue != null ||
                    (capsuleRenderer != null && empCheckSo.FindProperty("placeholderRenderer")?.objectReferenceValue != capsuleRenderer) ||
                    (cashRegisterObj != null && empCheckSo.FindProperty("registerTarget")?.objectReferenceValue == null))
                {
                    needsSync = true;
                }
            }

            Component voiceComp = null;
            if (voiceRoot != null)
            {
                Type voiceType = Type.GetType("EmployeeVoice.VoiceMovementIntegration, Assembly-CSharp");
                if (voiceType != null)
                {
                    voiceComp = voiceRoot.GetComponent(voiceType);
                    if (voiceComp != null)
                    {
                        SerializedObject voiceCheckSo = new SerializedObject(voiceComp);
                        if (voiceCheckSo.FindProperty("angerStrikeSurface")?.objectReferenceValue == null &&
                            FindCheckoutCounterStrikeCollider(storeMapRoot) != null)
                        {
                            needsSync = true;
                        }
                    }
                }
            }

            bool isExpandedMap = storeMapRoot != null && storeMapRoot.transform.Find("Layout_Rebuilt_2026") != null;
            GameObject destCashier = GameObject.Find("Dest_Cashier");
            if (isExpandedMap &&
                destCashier != null &&
                Vector3.Distance(destCashier.transform.position, UnifiedEmployeeCashierPos) > 0.1f)
            {
                needsSync = true;
            }

            GameObject targetCounter = GameObject.Find("Target_Counter");
            if (isExpandedMap &&
                targetCounter != null &&
                Vector3.Distance(targetCounter.transform.position, UnifiedEmployeeCashierPos) > 0.1f)
            {
                needsSync = true;
            }

            if (!needsSync) return;

            ConfigureEmployeeSkeletonVisualAndAnimation(npcRoot, cashRegisterObj);

            if (isExpandedMap && destCashier != null)
            {
                destCashier.transform.position = UnifiedEmployeeCashierPos;
                EditorUtility.SetDirty(destCashier);
            }

            if (isExpandedMap && targetCounter != null)
            {
                targetCounter.transform.position = UnifiedEmployeeCashierPos;
                EditorUtility.SetDirty(targetCounter);
            }

            if (voiceComp != null)
            {
                SerializedObject voiceSo = new SerializedObject(voiceComp);
                SerializedProperty strikeProp = voiceSo.FindProperty("angerStrikeSurface");
                if (strikeProp != null && strikeProp.objectReferenceValue == null)
                {
                    Collider strikeSurface = FindCheckoutCounterStrikeCollider(storeMapRoot);
                    if (strikeSurface != null)
                    {
                        strikeProp.objectReferenceValue = strikeSurface;
                        voiceSo.ApplyModifiedPropertiesWithoutUndo();
                        EditorUtility.SetDirty(voiceComp);
                    }
                }
            }

            EditorUtility.SetDirty(npcRoot);
            EditorSceneManager.MarkSceneDirty(activeScene);
            EditorSceneManager.SaveScene(activeScene);
            AssetDatabase.SaveAssets();
            Debug.Log("[OpenSourceTeam6.UI] 직원(Demo_Employee_NPC) 지정 모델(man_paramedic) 및 이동·휴식·체크아웃·분노 4종 애니메이션 동기화 완료!");
        }

        [MenuItem("OpenSourceTeam6/UI/Sync All Work Scene Systems")]
        public static void SyncWorkSceneAllBatch()
        {
            Scene scene = SceneManager.GetActiveScene();
            if (!scene.IsValid() || scene.path != WorkScenePath)
            {
                scene = EditorSceneManager.OpenScene(WorkScenePath, OpenSceneMode.Single);
            }

            if (!scene.IsValid())
            {
                Debug.LogError("[OpenSourceTeam6.UI] SJM_UI_Work.unity 씬을 열지 못했습니다.");
                return;
            }

            SyncBookAndReceiptModelsOnActiveScene();
            SyncAnimatedCustomerNpcSystemOnActiveScene();
            SyncUnifiedSharedCounterOnActiveScene();
            SyncAnimatedEmployeeSkeletonOnActiveScene();
            SyncPlayerAstronautAndWhisperOnActiveScene();
            SyncExteriorLobbyStageOnActiveScene();
            EditorSceneManager.SaveScene(scene);
            AssetDatabase.SaveAssets();
            Debug.Log("[OpenSourceTeam6.UI] SJM_UI_Work.unity 전체 동기화 완료!");
        }

        [MenuItem("OpenSourceTeam6/UI/Sync Player Astronaut Model")]
        private static void SyncPlayerAstronautAndWhisperOnActiveScene()
        {
            Scene activeScene = SceneManager.GetActiveScene();
            if (!activeScene.IsValid() || activeScene.path != WorkScenePath) return;

            bool dirty = false;

            GameObject playerRigObj = GameObject.Find("PlayerRig");
            if (playerRigObj != null)
            {
                PlayerRigController rigCtrl = playerRigObj.GetComponent<PlayerRigController>();
                Transform capsuleTr = playerRigObj.transform.Find("PlayerVisualCapsule");
                Renderer capsuleRenderer = capsuleTr != null ? capsuleTr.GetComponent<Renderer>() : null;
                Renderer primaryRenderer = ConfigurePlayerAstronautVisual(playerRigObj, rigCtrl, capsuleRenderer);

                WorkSceneCameraAndSensitivityController camCtrl = Object.FindAnyObjectByType<WorkSceneCameraAndSensitivityController>();
                if (camCtrl != null && primaryRenderer != null)
                {
                    SerializedObject camSo = new SerializedObject(camCtrl);
                    SerializedProperty visProp = camSo.FindProperty("playerVisualRenderer");
                    if (visProp != null && visProp.objectReferenceValue != primaryRenderer)
                    {
                        visProp.objectReferenceValue = primaryRenderer;
                        camSo.ApplyModifiedPropertiesWithoutUndo();
                        EditorUtility.SetDirty(camCtrl);
                    }
                }

                EditorUtility.SetDirty(playerRigObj);
                dirty = true;
            }

            GameObject voiceRoot = GameObject.Find(VoiceIntegrationRootName);
            if (voiceRoot != null)
            {
                Type voiceType = Type.GetType("EmployeeVoice.VoiceMovementIntegration, Assembly-CSharp");
                Component voiceComp = voiceType != null ? voiceRoot.GetComponent(voiceType) : null;
                if (voiceComp != null && File.Exists(WhisperModelAssetPath))
                {
                    SerializedObject voiceSo = new SerializedObject(voiceComp);
                    SerializedProperty modelProp = voiceSo.FindProperty("whisperModelPath");
                    SerializedProperty gpuProp = voiceSo.FindProperty("enableWhisperGpu");
                    bool voiceChanged = false;
                    if (modelProp != null && modelProp.stringValue != WhisperModelAssetPath)
                    {
                        modelProp.stringValue = WhisperModelAssetPath;
                        voiceChanged = true;
                    }
                    if (gpuProp != null && !gpuProp.boolValue)
                    {
                        gpuProp.boolValue = true;
                        voiceChanged = true;
                    }
                    if (voiceChanged)
                    {
                        voiceSo.ApplyModifiedPropertiesWithoutUndo();
                        EditorUtility.SetDirty(voiceComp);
                        dirty = true;
                    }
                }
            }

            if (dirty)
            {
                EditorSceneManager.MarkSceneDirty(activeScene);
                EditorSceneManager.SaveScene(activeScene);
                AssetDatabase.SaveAssets();
                Debug.Log("[OpenSourceTeam6.UI] 플레이어 우주복 모델(man_astronaut) 및 Whisper large-v3-turbo 설정 동기화 완료!");
            }
        }

        private static Renderer ConfigurePlayerAstronautVisual(
            GameObject playerInstance,
            PlayerRigController rigCtrl,
            Renderer fallbackCapsuleRenderer)
        {
            if (playerInstance == null) return fallbackCapsuleRenderer;

            GameObject astronautPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerAstronautPrefabPath);
            if (astronautPrefab == null)
            {
                if (rigCtrl != null && fallbackCapsuleRenderer != null)
                {
                    SerializedObject fallbackSo = new SerializedObject(rigCtrl);
                    SerializedProperty visualsProp = fallbackSo.FindProperty("localVisuals");
                    if (visualsProp != null)
                    {
                        visualsProp.arraySize = 1;
                        visualsProp.GetArrayElementAtIndex(0).objectReferenceValue = fallbackCapsuleRenderer;
                        fallbackSo.ApplyModifiedPropertiesWithoutUndo();
                    }
                }
                return fallbackCapsuleRenderer;
            }

            Transform capsuleTr = playerInstance.transform.Find("PlayerVisualCapsule");
            if (capsuleTr != null)
            {
                Renderer capRend = capsuleTr.GetComponent<Renderer>();
                if (capRend != null) capRend.enabled = false;
                capsuleTr.gameObject.SetActive(false);
            }

            Transform visualRootTr = playerInstance.transform.Find("PlayerVisualRoot");
            if (visualRootTr == null)
            {
                GameObject rootObj = new GameObject("PlayerVisualRoot");
                rootObj.transform.SetParent(playerInstance.transform, false);
                visualRootTr = rootObj.transform;
            }
            visualRootTr.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            visualRootTr.localScale = Vector3.one;

            Transform existingAstro = null;
            for (int i = visualRootTr.childCount - 1; i >= 0; i--)
            {
                Transform child = visualRootTr.GetChild(i);
                if (existingAstro == null &&
                    child != null &&
                    child.name.StartsWith(astronautPrefab.name, StringComparison.Ordinal))
                {
                    existingAstro = child;
                }
                else if (child != null)
                {
                    Object.DestroyImmediate(child.gameObject);
                }
            }

            GameObject astronautInstance;
            if (existingAstro != null)
            {
                astronautInstance = existingAstro.gameObject;
            }
            else
            {
                astronautInstance = (GameObject)PrefabUtility.InstantiatePrefab(astronautPrefab, visualRootTr);
                if (astronautInstance == null)
                {
                    astronautInstance = Object.Instantiate(astronautPrefab, visualRootTr, false);
                }
                astronautInstance.name = astronautPrefab.name;
            }

            astronautInstance.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            astronautInstance.transform.localScale = Vector3.one;
            DisableImportedSkeletonMovement(astronautInstance);

            RuntimeAnimatorController storeController = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(StoreCharacterControllerPath);
            Animator animator = astronautInstance.GetComponentInChildren<Animator>(true);
            if (animator != null)
            {
                if (storeController != null)
                {
                    animator.runtimeAnimatorController = storeController;
                }
                animator.applyRootMotion = false;
                animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                animator.enabled = true;
            }

            Renderer[] renderers = visualRootTr.GetComponentsInChildren<Renderer>(true);
            if (rigCtrl != null)
            {
                SerializedObject rigSo = new SerializedObject(rigCtrl);
                SerializedProperty visualsProp = rigSo.FindProperty("localVisuals");
                if (visualsProp != null)
                {
                    visualsProp.arraySize = renderers.Length;
                    for (int i = 0; i < renderers.Length; i++)
                    {
                        visualsProp.GetArrayElementAtIndex(i).objectReferenceValue = renderers[i];
                    }
                    rigSo.ApplyModifiedPropertiesWithoutUndo();
                }
            }

            return renderers.Length > 0 ? renderers[0] : fallbackCapsuleRenderer;
        }

        private static bool HasActiveImportedSkeletonBehaviours(GameObject visualRoot)
        {
            if (visualRoot == null) return false;
            foreach (Behaviour behaviour in visualRoot.GetComponentsInChildren<Behaviour>(true))
            {
                if (behaviour != null && behaviour.enabled &&
                    (behaviour is NavMeshAgent ||
                     behaviour.GetType().Name.EndsWith("_WanderScript", StringComparison.Ordinal) ||
                     behaviour.GetType().Name == "PolyMorpher"))
                {
                    return true;
                }
            }

            foreach (Collider col in visualRoot.GetComponentsInChildren<Collider>(true))
            {
                if (col != null && col.enabled)
                {
                    return true;
                }
            }

            return false;
        }

        private static void ConfigureEmployeeSkeletonVisualAndAnimation(GameObject npcRoot, GameObject counterRegisterObj)
        {
            if (npcRoot == null) return;

            GameObject skeletonPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(EmployeeSkeletonPrefabPath);
            RuntimeAnimatorController storeController = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(StoreCharacterControllerPath);
            if (skeletonPrefab == null || storeController == null)
            {
                Debug.LogWarning("[OpenSourceTeam6.UI] 지정 직원 모델(man_paramedic.prefab) 또는 HJU_StoreCharacter.controller를 찾지 못해 연결을 건너뜁니다.");
                return;
            }

            NavMeshAgent empAgent = npcRoot.GetComponent<NavMeshAgent>();
            if (empAgent != null)
            {
                empAgent.height = 1.75f;
            }

            Transform capsuleTr = npcRoot.transform.Find("EmployeeVisualCapsule");
            Renderer capsuleRenderer = capsuleTr != null ? capsuleTr.GetComponent<Renderer>() : null;
            if (capsuleRenderer != null)
            {
                capsuleRenderer.enabled = false;
            }

            Transform visualRootTr = npcRoot.transform.Find("EmployeeVisualRoot");
            if (visualRootTr == null)
            {
                GameObject visualRootObj = new GameObject("EmployeeVisualRoot");
                visualRootObj.transform.SetParent(npcRoot.transform, false);
                visualRootTr = visualRootObj.transform;
            }
            visualRootTr.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            visualRootTr.localScale = Vector3.one;

            Transform existingSkeleton = null;
            for (int i = visualRootTr.childCount - 1; i >= 0; i--)
            {
                Transform child = visualRootTr.GetChild(i);
                if (existingSkeleton == null &&
                    child != null &&
                    child.name.StartsWith(skeletonPrefab.name, StringComparison.Ordinal))
                {
                    existingSkeleton = child;
                }
                else if (child != null)
                {
                    Object.DestroyImmediate(child.gameObject);
                }
            }

            GameObject skeletonInstance;
            if (existingSkeleton != null)
            {
                skeletonInstance = existingSkeleton.gameObject;
            }
            else
            {
                skeletonInstance = (GameObject)PrefabUtility.InstantiatePrefab(skeletonPrefab, visualRootTr);
                if (skeletonInstance == null)
                {
                    skeletonInstance = Object.Instantiate(skeletonPrefab, visualRootTr, false);
                }
                skeletonInstance.name = skeletonPrefab.name;
            }

            skeletonInstance.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            skeletonInstance.transform.localScale = Vector3.one;
            DisableImportedSkeletonMovement(skeletonInstance);

            Animator animator = skeletonInstance.GetComponentInChildren<Animator>(true);
            if (animator != null)
            {
                animator.runtimeAnimatorController = storeController;
                animator.applyRootMotion = false;
                animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                animator.enabled = true;
            }

            NpcCharacterAnimation presenter = animator != null
                ? (animator.GetComponent<NpcCharacterAnimation>() ?? animator.gameObject.AddComponent<NpcCharacterAnimation>())
                : null;

            Transform registerTapPoint = null;
            if (counterRegisterObj != null)
            {
                Transform existingTap = counterRegisterObj.transform.Find("Employee_RegisterTapPoint");
                if (existingTap == null)
                {
                    GameObject tapObj = new GameObject("Employee_RegisterTapPoint");
                    tapObj.transform.SetParent(counterRegisterObj.transform, false);
                    tapObj.transform.localPosition = new Vector3(0f, 0.16f, -0.06f);
                    tapObj.transform.localRotation = Quaternion.identity;
                    existingTap = tapObj.transform;
                }
                registerTapPoint = existingTap;
            }

            NpcEmployeeAnimation empAnim = npcRoot.GetComponent<NpcEmployeeAnimation>();
            if (empAnim == null)
            {
                empAnim = npcRoot.AddComponent<NpcEmployeeAnimation>();
            }

            SerializedObject empSo = new SerializedObject(empAnim);
            SetObjProp(empSo, "presenter", presenter);
            SetObjProp(empSo, "characterRoster", null);
            SetObjProp(empSo, "employeeIdentifierPrefab", null);
            SetObjProp(empSo, "placeholderRenderer", capsuleRenderer);
            if (registerTapPoint != null)
            {
                SetObjProp(empSo, "registerTarget", registerTapPoint);
            }
            empSo.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void DisableImportedSkeletonMovement(GameObject visual)
        {
            if (visual == null) return;

            foreach (Behaviour behaviour in visual.GetComponentsInChildren<Behaviour>(true))
            {
                if (behaviour != null &&
                    (behaviour is NavMeshAgent ||
                     behaviour.GetType().Name.EndsWith("_WanderScript", StringComparison.Ordinal) ||
                     behaviour.GetType().Name == "PolyMorpher"))
                {
                    behaviour.enabled = false;
                }
            }

            foreach (Collider col in visual.GetComponentsInChildren<Collider>(true))
            {
                if (col != null)
                {
                    col.enabled = false;
                }
            }

            foreach (Rigidbody body in visual.GetComponentsInChildren<Rigidbody>(true))
            {
                if (body != null)
                {
                    body.isKinematic = true;
                }
            }
        }

        private static Collider FindCheckoutCounterStrikeCollider(GameObject storeMapRoot)
        {
            Transform checkout = storeMapRoot != null ? storeMapRoot.transform.Find("Checkout_1") : null;
            if (checkout == null)
            {
                GameObject checkoutObj = GameObject.Find("Checkout_1");
                checkout = checkoutObj != null ? checkoutObj.transform : null;
            }
            if (checkout == null) return null;

            foreach (string name in new[] { "Counter_Top", "Counter_Base" })
            {
                Transform part = checkout.Find(name);
                Collider col = part != null ? part.GetComponent<Collider>() : null;
                if (col != null && col.enabled && col.gameObject.activeInHierarchy)
                {
                    return col;
                }
            }

            foreach (Collider col in checkout.GetComponentsInChildren<Collider>(false))
            {
                if (col != null && col.enabled && !col.isTrigger &&
                    col.bounds.max.y >= 0.65f && col.bounds.max.y <= 1.30f)
                {
                    return col;
                }
            }

            return null;
        }

        [MenuItem("OpenSourceTeam6/UI/Sync Exterior Lobby Stage & Smoking Character")]
        private static void ForceSyncExteriorLobbyStageMenu()
        {
            SyncExteriorLobbyStageOnActiveScene(true);
        }

        private static void SyncExteriorLobbyStageOnActiveScene(bool force = false)
        {
            Scene activeScene = SceneManager.GetActiveScene();
            if (!activeScene.IsValid() || activeScene.path != WorkScenePath) return;

            GameObject storeMapRoot = GameObject.Find("ConvenienceStore_Map");
            GameObject stageRootObj = GameObject.Find("Demo_StoreStage");
            GameObject lobbyCamObj = GameObject.Find("LobbyOverviewCamera");
            if (storeMapRoot == null || stageRootObj == null || lobbyCamObj == null) return;

            Camera lobbyCam = lobbyCamObj.GetComponent<Camera>();
            WorkSceneCameraAndSensitivityController camSensCtrl = lobbyCamObj.GetComponent<WorkSceneCameraAndSensitivityController>();
            if (lobbyCam == null || camSensCtrl == null) return;

            RuntimeAnimatorController crouchCtrl = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(LobbyCrouchControllerPath);
            AnimatorController ac = crouchCtrl as AnimatorController;
            bool hasValidIk = ac != null && ac.layers != null && ac.layers.Length > 0 && ac.layers[0].iKPass;
            bool hasSeatedClip = ac != null && ac.layers != null && ac.layers.Length > 0 &&
                                 ac.layers[0].stateMachine != null &&
                                 ac.layers[0].stateMachine.defaultState != null &&
                                 ac.layers[0].stateMachine.defaultState.motion != null &&
                                 ac.layers[0].stateMachine.defaultState.motion.name == LobbySittingClipName;

            Transform exteriorTr = stageRootObj.transform.Find(LobbyExteriorStageName);
            Transform heroTr = stageRootObj.transform.Find(LobbyHeroRootName);
            Transform chairTr = heroTr != null ? heroTr.Find(LobbyChairRootName) : null;
            LobbySmokingCharacterController smokingCtrl = heroTr != null
                ? heroTr.GetComponentInChildren<LobbySmokingCharacterController>(true)
                : null;
            GameObject expectedHeroPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(LobbyHeroPrefabPath);
            bool hasExpectedHeroVisual = heroTr != null && expectedHeroPrefab != null &&
                                         heroTr.Find(expectedHeroPrefab.name + "_LobbyVisual") != null;

            SerializedObject camSo = new SerializedObject(camSensCtrl);
            GameObject wiredHero = camSo.FindProperty("lobbyHeroCharacterRoot")?.objectReferenceValue as GameObject;

            ComputeExteriorLobbyLayout(storeMapRoot, out Bounds floorBounds, out _, out _, out _, out _, out _);

            bool needsSync =
                force ||
                exteriorTr == null ||
                heroTr == null ||
                chairTr == null ||
                smokingCtrl == null ||
                !hasValidIk ||
                !hasSeatedClip ||
                !hasExpectedHeroVisual ||
                (heroTr != null && heroTr.position.z > floorBounds.max.z + 3.0f) ||
                lobbyCamObj.transform.position.z < storeMapRoot.transform.position.z + 2.0f ||
                Mathf.Abs(lobbyCam.fieldOfView - 46f) > 0.5f ||
                wiredHero != (heroTr != null ? heroTr.gameObject : null);

            if (!needsSync) return;

            Font uiFont = ResolvePrimaryUiFont();
            BuildOrRefreshExteriorLobbyStage(storeMapRoot, stageRootObj.transform, lobbyCam, camSensCtrl, uiFont);

            EditorUtility.SetDirty(stageRootObj);
            EditorUtility.SetDirty(lobbyCamObj);
            EditorUtility.SetDirty(camSensCtrl);
            EditorSceneManager.MarkSceneDirty(activeScene);
            EditorSceneManager.SaveScene(activeScene);
            AssetDatabase.SaveAssets();
            Debug.Log("[OpenSourceTeam6.UI] 로비 야외 도로·편의점 간판·야외 의자 착석 흡연 캐릭터 및 카메라 구도 동기화 완료!");
        }

        private static AnimatorController EnsureLobbyCrouchAnimatorController()
        {
            EnsureLobbyFolder();

            AnimatorController controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(LobbyCrouchControllerPath);
            if (controller == null)
            {
                controller = AnimatorController.CreateAnimatorControllerAtPath(LobbyCrouchControllerPath);
            }

            AnimationClip poseClip = LoadLobbyCrouchClip();
            AnimatorControllerLayer[] layers = controller.layers;
            if (layers != null && layers.Length > 0)
            {
                layers[0].iKPass = true;
                AnimatorStateMachine sm = layers[0].stateMachine;
                if (sm != null)
                {
                    AnimatorState targetState = sm.defaultState;
                    if (targetState == null)
                    {
                        ChildAnimatorState[] states = sm.states;
                        for (int i = 0; i < states.Length; i++)
                        {
                            if (states[i].state != null)
                            {
                                targetState = states[i].state;
                                break;
                            }
                        }
                    }

                    if (targetState == null)
                    {
                        targetState = sm.AddState("Lobby_Sitting_Smoking");
                    }
                    else
                    {
                        targetState.name = "Lobby_Sitting_Smoking";
                    }

                    if (poseClip != null)
                    {
                        targetState.motion = poseClip;
                    }
                    sm.defaultState = targetState;
                }

                controller.layers = layers;
            }

            EditorUtility.SetDirty(controller);
            AssetDatabase.SaveAssets();
            return controller;
        }

        private static AnimationClip LoadLobbyCrouchClip()
        {
            Object[] sitAssets = AssetDatabase.LoadAllAssetsAtPath(LobbySittingAnimFbxPath);
            AnimationClip sitFallback = null;
            for (int i = 0; i < sitAssets.Length; i++)
            {
                AnimationClip clip = sitAssets[i] as AnimationClip;
                if (clip == null || clip.name.StartsWith("__preview__", StringComparison.OrdinalIgnoreCase)) continue;
                if (clip.name == LobbySittingClipName) return clip;
                if (clip.name == "Sitting_Floor_Idle") sitFallback = clip;
            }
            if (sitFallback != null) return sitFallback;

            Object[] assets = AssetDatabase.LoadAllAssetsAtPath(LobbyCrouchAnimFbxPath);
            AnimationClip fallback = null;
            for (int i = 0; i < assets.Length; i++)
            {
                AnimationClip clip = assets[i] as AnimationClip;
                if (clip == null || clip.name.StartsWith("__preview__", StringComparison.OrdinalIgnoreCase)) continue;
                if (clip.name == "Idle_Crouching") return clip;
                if (fallback == null) fallback = clip;
            }
            return fallback;
        }

        private static void EnsureLobbyFolder()
        {
            if (!AssetDatabase.IsValidFolder("Assets/_Project/SongJaeMyeong/Assets"))
                AssetDatabase.CreateFolder("Assets/_Project/SongJaeMyeong", "Assets");
            if (!AssetDatabase.IsValidFolder(LobbyAssetDir))
                AssetDatabase.CreateFolder("Assets/_Project/SongJaeMyeong/Assets", "Lobby");
        }

        private static Material EnsureLobbyUrpMaterial(string fileName, Color baseColor, Color emissionColor = default)
        {
            EnsureLobbyFolder();
            string matPath = $"{LobbyAssetDir}/{fileName}.mat";
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (mat == null)
            {
                Shader litShader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                mat = new Material(litShader);
                AssetDatabase.CreateAsset(mat, matPath);
            }

            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", baseColor);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", baseColor);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", 0.25f);
            if (emissionColor.maxColorComponent > 0.01f && mat.HasProperty("_EmissionColor"))
            {
                mat.EnableKeyword("_EMISSION");
                mat.SetColor("_EmissionColor", emissionColor);
            }
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static void ComputeExteriorLobbyLayout(
            GameObject storeMapRoot,
            out Bounds floorBounds,
            out float doorX,
            out Vector3 camPos,
            out Vector3 camLookTarget,
            out Vector3 charPos,
            out Quaternion charRot)
        {
            floorBounds = new Bounds(new Vector3(0f, -0.12f, 0f), new Vector3(17.0f, 0.24f, 11.0f));
            doorX = 5.45f;
            float sidewalkTopY = 0f;

            if (storeMapRoot != null)
            {
                Transform floorTr = storeMapRoot.transform.Find("Architecture/Floor");
                Renderer floorRend = floorTr != null ? floorTr.GetComponent<Renderer>() : null;
                if (floorRend != null)
                {
                    floorBounds = floorRend.bounds;
                }

                Transform doorTr = storeMapRoot.transform.Find("Storefront/Door_Threshold");
                if (doorTr != null)
                {
                    doorX = doorTr.position.x;
                }

                Transform sidewalkTr = storeMapRoot.transform.Find("Outdoor_View/Sidewalk");
                Renderer sidewalkRend = sidewalkTr != null ? sidewalkTr.GetComponent<Renderer>() : null;
                if (sidewalkRend != null)
                {
                    sidewalkTopY = Mathf.Clamp(sidewalkRend.bounds.max.y, -0.08f, 0.12f);
                }
            }

            float rightX = floorBounds.max.x;
            float frontZ = floorBounds.max.z;

            camPos = new Vector3(rightX + 4.1f, 1.22f, frontZ + 7.3f);
            camLookTarget = new Vector3(rightX - 2.1f, 1.50f, frontZ - 0.2f);

            // 편의점 출입문(doorX) 바로 옆 매장 인도에 의자를 놓고 바깥쪽을 바라보며 앉아 쉬는 구도
            float charX = Mathf.Min(doorX + 1.75f, rightX - 0.55f);
            charPos = new Vector3(charX, sidewalkTopY, frontZ + 0.78f);
            charRot = Quaternion.LookRotation(new Vector3(0.24f, 0f, 1f).normalized, Vector3.up);
        }

        private static void BuildOrRefreshExteriorLobbyStage(
            GameObject storeMapRoot,
            Transform stageRoot,
            Camera lobbyCam,
            WorkSceneCameraAndSensitivityController camSensCtrl,
            Font uiFont)
        {
            if (stageRoot == null || lobbyCam == null) return;

            ComputeExteriorLobbyLayout(
                storeMapRoot,
                out Bounds floorBounds,
                out _,
                out Vector3 camPos,
                out Vector3 camLookTarget,
                out Vector3 charPos,
                out Quaternion charRot);

            lobbyCam.transform.position = camPos;
            lobbyCam.transform.rotation = Quaternion.LookRotation(camLookTarget - camPos, Vector3.up);
            lobbyCam.fieldOfView = 46f;
            lobbyCam.nearClipPlane = 0.08f;

            // 1. 야외 도로·인도 확장 + 편의점 정면 간판 구축 (충돌체 없이 순수 시각 오브젝트)
            Transform oldExterior = stageRoot.Find(LobbyExteriorStageName);
            if (oldExterior != null) Object.DestroyImmediate(oldExterior.gameObject);

            GameObject exteriorRoot = new GameObject(LobbyExteriorStageName);
            exteriorRoot.transform.SetParent(stageRoot, false);

            Material signNavyMat = EnsureLobbyUrpMaterial("Mat_LobbySignNavy", new Color(0.08f, 0.14f, 0.24f, 1f));
            Material signMintMat = EnsureLobbyUrpMaterial("Mat_LobbySignMint", new Color(0.14f, 0.86f, 0.72f, 1f), new Color(0.04f, 0.24f, 0.20f, 1f));
            Material signAmberMat = EnsureLobbyUrpMaterial("Mat_LobbySignAmber", new Color(0.96f, 0.68f, 0.18f, 1f), new Color(0.24f, 0.15f, 0.02f, 1f));
            Material asphaltMat = EnsureLobbyUrpMaterial("Mat_LobbyAsphalt", new Color(0.14f, 0.15f, 0.17f, 1f));
            Material roadStripeMat = EnsureLobbyUrpMaterial("Mat_LobbyRoadStripe", new Color(0.90f, 0.91f, 0.92f, 1f));
            Material sidewalkMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/_Project/LeeSeungJae/Assets/ConvenienceStoreMaterials/Pavement.mat")
                                   ?? EnsureLobbyUrpMaterial("Mat_LobbySidewalk", new Color(0.46f, 0.48f, 0.51f, 1f));
            Material curbMat = EnsureLobbyUrpMaterial("Mat_LobbyCurb", new Color(0.56f, 0.58f, 0.61f, 1f));
            Material horizonMat = EnsureLobbyUrpMaterial("Mat_LobbyGroundFill", new Color(0.22f, 0.24f, 0.27f, 1f));

            float storeCenterX = floorBounds.center.x;
            float storeWidth = floorBounds.size.x;
            float frontZ = floorBounds.max.z;

            // 1-A. 편의점 상단 정면 간판 ("24H 편의점" + 민트/앰버 브랜드 띠)
            GameObject signRoot = new GameObject("Storefront_RoofSign");
            signRoot.transform.SetParent(exteriorRoot.transform, false);
            CreateExteriorBox("SignFascia_Body", signRoot.transform, new Vector3(storeCenterX, 3.39f, frontZ + 0.16f), new Vector3(storeWidth + 0.36f, 0.78f, 0.36f), signNavyMat);
            CreateExteriorBox("SignStripe_Mint", signRoot.transform, new Vector3(storeCenterX, 3.68f, frontZ + 0.345f), new Vector3(storeWidth + 0.36f, 0.11f, 0.03f), signMintMat);
            CreateExteriorBox("SignStripe_Amber", signRoot.transform, new Vector3(storeCenterX, 3.09f, frontZ + 0.345f), new Vector3(storeWidth + 0.36f, 0.09f, 0.03f), signAmberMat);

            GameObject signCanvasObj = new GameObject("StorefrontSignCanvas", typeof(RectTransform));
            signCanvasObj.transform.SetParent(signRoot.transform, false);
            Canvas signCanvas = signCanvasObj.AddComponent<Canvas>();
            signCanvas.renderMode = RenderMode.WorldSpace;
            signCanvas.sortingOrder = 5;
            RectTransform signRt = signCanvasObj.GetComponent<RectTransform>();
            signRt.position = new Vector3(storeCenterX + 1.2f, 3.39f, frontZ + 0.365f);
            signRt.rotation = Quaternion.Euler(0f, 180f, 0f);
            signRt.sizeDelta = new Vector2(1200f, 220f);
            signRt.localScale = new Vector3(0.0038f, 0.0038f, 0.0038f);

            Text signTxt = CreateText(
                "SignTitleText",
                signCanvasObj.transform,
                uiFont,
                "24H  블랙 기업 편의점",
                116,
                FontStyle.Bold,
                Color.white,
                TextAnchor.MiddleCenter);
            signTxt.horizontalOverflow = HorizontalWrapMode.Overflow;
            signTxt.raycastTarget = false;
            StretchFull(signTxt.rectTransform);
            Outline signOutline = signTxt.gameObject.AddComponent<Outline>();
            signOutline.effectColor = new Color(0.03f, 0.08f, 0.12f, 0.9f);
            signOutline.effectDistance = new Vector2(3f, -3f);

            // 1-B. 야외 인도 확장 + 2차선 도로 + 중앙선 점선 + 카메라 쪽 인도
            GameObject streetRoot = new GameObject("Exterior_Street");
            streetRoot.transform.SetParent(exteriorRoot.transform, false);

            // 기존 Outdoor_View/Sidewalk(floorBounds 범위) 좌우 바깥쪽만 메워서 Z-fighting 방지
            CreateExteriorBox("Sidewalk_StoreRightExt", streetRoot.transform, new Vector3(floorBounds.max.x + 12f, -0.08f, frontZ + 0.95f), new Vector3(24f, 0.14f, 2.2f), sidewalkMat);
            CreateExteriorBox("Sidewalk_StoreLeftExt", streetRoot.transform, new Vector3(floorBounds.min.x - 12f, -0.08f, frontZ + 0.95f), new Vector3(24f, 0.14f, 2.2f), sidewalkMat);
            CreateExteriorBox("Curb_StoreSide", streetRoot.transform, new Vector3(storeCenterX, -0.01f, frontZ + 2.08f), new Vector3(72f, 0.08f, 0.14f), curbMat);

            // 2차선 아스팔트 도로 (z = frontZ + 2.15 .. frontZ + 7.15)
            CreateExteriorBox("Road_Asphalt", streetRoot.transform, new Vector3(storeCenterX, -0.11f, frontZ + 4.65f), new Vector3(72f, 0.10f, 5.0f), asphaltMat);
            for (int i = -10; i <= 10; i++)
            {
                CreateExteriorBox(
                    $"Road_CenterDash_{i + 10}",
                    streetRoot.transform,
                    new Vector3(storeCenterX + i * 3.2f, -0.056f, frontZ + 4.65f),
                    new Vector3(1.55f, 0.01f, 0.16f),
                    roadStripeMat);
            }

            // 카메라·주인공 쪽 연석 + 넓은 인도 (topY = 0.0)
            CreateExteriorBox("Curb_NearSide", streetRoot.transform, new Vector3(storeCenterX, -0.02f, frontZ + 7.12f), new Vector3(72f, 0.08f, 0.14f), curbMat);
            CreateExteriorBox("Sidewalk_NearForeground", streetRoot.transform, new Vector3(storeCenterX, -0.05f, frontZ + 14.2f), new Vector3(72f, 0.10f, 14.0f), sidewalkMat);
            CreateExteriorBox("Ground_HorizonFill", streetRoot.transform, new Vector3(storeCenterX, -0.22f, frontZ + 4.0f), new Vector3(160f, 0.10f, 140f), horizonMat);

            // 2. 로비 전용 야외 의자 + 앉아서 담배 피우는 캐릭터 배치 (게임 시작 시 WorkSceneCameraAndSensitivityController가 SetActive(false))
            Transform oldHero = stageRoot.Find(LobbyHeroRootName);
            if (oldHero != null) Object.DestroyImmediate(oldHero.gameObject);

            GameObject heroPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(LobbyHeroPrefabPath)
                                    ?? AssetDatabase.LoadAssetAtPath<GameObject>(LobbyHeroFallbackPrefabPath);
            AnimatorController crouchController = EnsureLobbyCrouchAnimatorController();

            GameObject heroRoot = new GameObject(LobbyHeroRootName);
            heroRoot.transform.SetParent(stageRoot, false);
            heroRoot.transform.SetPositionAndRotation(charPos, charRot);

            BuildLobbyOutdoorChair(
                heroRoot.transform,
                out Transform chairRootTr,
                out Transform chairSeatAssemblyTr,
                out Transform chairLegsAssemblyTr);

            if (heroPrefab != null)
            {
                GameObject heroVisual = (GameObject)PrefabUtility.InstantiatePrefab(heroPrefab, heroRoot.transform);
                if (heroVisual == null)
                {
                    heroVisual = Object.Instantiate(heroPrefab, heroRoot.transform, false);
                }
                heroVisual.name = heroPrefab.name + "_LobbyVisual";
                heroVisual.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
                heroVisual.transform.localScale = Vector3.one;
                DisableImportedSkeletonMovement(heroVisual);

                Animator heroAnim = heroVisual.GetComponentInChildren<Animator>(true);
                if (heroAnim != null)
                {
                    if (crouchController != null)
                    {
                        heroAnim.runtimeAnimatorController = crouchController;
                    }
                    heroAnim.applyRootMotion = false;
                    heroAnim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                    heroAnim.enabled = true;
                    LobbySmokingCharacterController smokeCtrl = heroAnim.GetComponent<LobbySmokingCharacterController>()
                        ?? heroAnim.gameObject.AddComponent<LobbySmokingCharacterController>();
                    SerializedObject smokeSo = new SerializedObject(smokeCtrl);
                    SetObjProp(smokeSo, "chairRoot", chairRootTr);
                    SetObjProp(smokeSo, "chairSeatAssembly", chairSeatAssemblyTr);
                    SetObjProp(smokeSo, "chairLegsAssembly", chairLegsAssemblyTr);
                    smokeSo.ApplyModifiedPropertiesWithoutUndo();
                }
            }

            if (camSensCtrl != null)
            {
                SerializedObject camSo = new SerializedObject(camSensCtrl);
                SetObjProp(camSo, "lobbyHeroCharacterRoot", heroRoot);
                SerializedProperty swayProp = camSo.FindProperty("lobbyGentleYawSwayDegrees");
                if (swayProp != null)
                {
                    swayProp.floatValue = 0.6f;
                }
                camSo.ApplyModifiedPropertiesWithoutUndo();
            }
        }

        private static void BuildLobbyOutdoorChair(
            Transform heroRoot,
            out Transform chairRoot,
            out Transform seatAssembly,
            out Transform legsAssembly)
        {
            GameObject chairObj = new GameObject(LobbyChairRootName);
            chairObj.transform.SetParent(heroRoot, false);
            chairObj.transform.SetLocalPositionAndRotation(new Vector3(0f, 0f, 0.04f), Quaternion.identity);
            chairRoot = chairObj.transform;

            Material seatMat = EnsureLobbyUrpMaterial("Mat_LobbyChairSeat", new Color(0.14f, 0.15f, 0.18f, 1f));
            Material metalMat = EnsureLobbyUrpMaterial("Mat_LobbyChairMetal", new Color(0.25f, 0.27f, 0.31f, 1f));
            if (metalMat != null)
            {
                if (metalMat.HasProperty("_Metallic")) metalMat.SetFloat("_Metallic", 0.55f);
                if (metalMat.HasProperty("_Smoothness")) metalMat.SetFloat("_Smoothness", 0.55f);
                EditorUtility.SetDirty(metalMat);
            }

            GameObject seatAsmObj = new GameObject("ChairSeatAssembly");
            seatAsmObj.transform.SetParent(chairRoot, false);
            seatAsmObj.transform.localPosition = new Vector3(0f, 0.44f, 0f);
            seatAssembly = seatAsmObj.transform;

            // 좌판 쿠션 + 등받이 프레임/슬랫 (상단 y=0 기준 아래로 -0.05m 두께)
            CreateLocalChairPart("Seat_Cushion", seatAssembly, new Vector3(0f, -0.025f, 0.02f), Quaternion.identity, new Vector3(0.48f, 0.05f, 0.44f), seatMat);
            Quaternion backTilt = Quaternion.Euler(-8f, 0f, 0f);
            CreateLocalChairPart("Back_PostLeft", seatAssembly, new Vector3(-0.20f, 0.20f, -0.18f), backTilt, new Vector3(0.032f, 0.44f, 0.032f), metalMat);
            CreateLocalChairPart("Back_PostRight", seatAssembly, new Vector3(0.20f, 0.20f, -0.18f), backTilt, new Vector3(0.032f, 0.44f, 0.032f), metalMat);
            CreateLocalChairPart("Back_SlatUpper", seatAssembly, new Vector3(0f, 0.33f, -0.20f), backTilt, new Vector3(0.44f, 0.13f, 0.032f), seatMat);
            CreateLocalChairPart("Back_SlatMid", seatAssembly, new Vector3(0f, 0.16f, -0.175f), backTilt, new Vector3(0.44f, 0.10f, 0.032f), seatMat);

            GameObject legsAsmObj = new GameObject("ChairLegsAssembly");
            legsAsmObj.transform.SetParent(chairRoot, false);
            legsAsmObj.transform.localPosition = Vector3.zero;
            legsAssembly = legsAsmObj.transform;

            // 4개 스틸 다리 + 좌우 가로 보강대 (높이 0.44m 기준 스케일링)
            CreateLocalChairPart("Leg_FL", legsAssembly, new Vector3(-0.20f, 0.20f, 0.19f), Quaternion.identity, new Vector3(0.032f, 0.40f, 0.032f), metalMat);
            CreateLocalChairPart("Leg_FR", legsAssembly, new Vector3(0.20f, 0.20f, 0.19f), Quaternion.identity, new Vector3(0.032f, 0.40f, 0.032f), metalMat);
            CreateLocalChairPart("Leg_BL", legsAssembly, new Vector3(-0.20f, 0.20f, -0.17f), Quaternion.identity, new Vector3(0.032f, 0.40f, 0.032f), metalMat);
            CreateLocalChairPart("Leg_BR", legsAssembly, new Vector3(0.20f, 0.20f, -0.17f), Quaternion.identity, new Vector3(0.032f, 0.40f, 0.032f), metalMat);
            CreateLocalChairPart("Brace_Left", legsAssembly, new Vector3(-0.20f, 0.13f, 0.01f), Quaternion.identity, new Vector3(0.022f, 0.022f, 0.36f), metalMat);
            CreateLocalChairPart("Brace_Right", legsAssembly, new Vector3(0.20f, 0.13f, 0.01f), Quaternion.identity, new Vector3(0.022f, 0.022f, 0.36f), metalMat);
        }

        private static GameObject CreateLocalChairPart(
            string partName,
            Transform parent,
            Vector3 localPos,
            Quaternion localRot,
            Vector3 localScale,
            Material mat)
        {
            GameObject part = GameObject.CreatePrimitive(PrimitiveType.Cube);
            part.name = partName;
            Collider col = part.GetComponent<Collider>();
            if (col != null) Object.DestroyImmediate(col);
            part.transform.SetParent(parent, false);
            part.transform.localPosition = localPos;
            part.transform.localRotation = localRot;
            part.transform.localScale = localScale;
            Renderer rend = part.GetComponent<Renderer>();
            if (rend != null && mat != null)
            {
                rend.sharedMaterial = mat;
            }
            return part;
        }

        private static GameObject CreateExteriorBox(
            string objName,
            Transform parent,
            Vector3 worldPos,
            Vector3 worldScale,
            Material mat)
        {
            GameObject box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            box.name = objName;
            Collider col = box.GetComponent<Collider>();
            if (col != null) Object.DestroyImmediate(col);
            box.transform.SetParent(parent, false);
            box.transform.position = worldPos;
            box.transform.localScale = worldScale;
            Renderer rend = box.GetComponent<Renderer>();
            if (rend != null && mat != null)
            {
                rend.sharedMaterial = mat;
            }
            return box;
        }

        private static NpcPopulationController BuildConvenienceStoreCustomerNpcSystem(Transform parent, GameObject storeMapRoot)
        {
            LoadAnimatedCustomerAssets(
                out GameObject customerPrefab,
                out GameObject pedestrianPrefab,
                out NpcCharacterRoster roster,
                out GameObject productPrefab);
            if (customerPrefab == null || pedestrianPrefab == null || productPrefab == null)
            {
                return null;
            }

            GameObject npcSysObj = new GameObject("Store_CustomerNpcSystem");
            npcSysObj.transform.SetParent(parent, false);

            bool isExpandedMap = storeMapRoot != null && storeMapRoot.transform.Find("Layout_Rebuilt_2026") != null;
            Vector3 leftSidewalkPos = new Vector3(-5.20f, 0f, 4.65f);
            Vector3 rightSidewalkPos = new Vector3(5.20f, 0f, 4.65f);
            Vector3 entrancePos = new Vector3(4.25f, 0f, 3.05f);
            Vector3 shelfPos = new Vector3(-0.90f, 0f, 0.65f);
            Vector3 exitPos = new Vector3(4.25f, 0f, 4.35f);

            if (isExpandedMap)
            {
                Transform arch = storeMapRoot.transform.Find("Architecture");
                Transform floorTr = arch != null ? arch.Find("Floor") : null;
                Renderer floorRend = floorTr != null ? floorTr.GetComponent<Renderer>() : null;
                if (floorRend != null)
                {
                    Bounds fb = floorRend.bounds;
                    const float doorX = 5.45f;
                    leftSidewalkPos = new Vector3(fb.min.x + 1.8f, 0f, fb.max.z + 0.95f);
                    rightSidewalkPos = new Vector3(fb.max.x - 1.8f, 0f, fb.max.z + 0.95f);
                    entrancePos = new Vector3(doorX, 0f, fb.max.z - 0.65f);
                    exitPos = new Vector3(doorX, 0f, fb.max.z + 0.65f);
                    shelfPos = new Vector3(-0.75f, 0f, 2.60f);
                }
            }

            Transform leftSidewalk = CreateEmptyWaypoint(npcSysObj.transform, "Sidewalk_Left", leftSidewalkPos);
            Transform rightSidewalk = CreateEmptyWaypoint(npcSysObj.transform, "Sidewalk_Right", rightSidewalkPos);
            Transform entrance = CreateEmptyWaypoint(npcSysObj.transform, "Customer_Entrance", entrancePos);
            Transform shelf = CreateEmptyWaypoint(npcSysObj.transform, "Customer_Shelf", shelfPos);
            Transform checkout = CreateEmptyWaypoint(npcSysObj.transform, "Customer_Checkout", UnifiedCheckoutPos);
            Transform exit = CreateEmptyWaypoint(npcSysObj.transform, "Customer_Exit", exitPos);

            NpcPopulationController population = npcSysObj.AddComponent<NpcPopulationController>();
            SerializedObject popSo = new SerializedObject(population);
            popSo.FindProperty("leftSidewalkZone").objectReferenceValue = leftSidewalk;
            popSo.FindProperty("rightSidewalkZone").objectReferenceValue = rightSidewalk;
            popSo.FindProperty("sidewalkZoneSize").vector2Value = new Vector2(2.2f, 1.3f);
            popSo.FindProperty("entrance").objectReferenceValue = entrance;
            popSo.FindProperty("shelf").objectReferenceValue = shelf;
            popSo.FindProperty("checkout").objectReferenceValue = checkout;
            popSo.FindProperty("exit").objectReferenceValue = exit;

            ApplyDoubledCustomerPopulationConfig(popSo, npcSysObj.transform);

            popSo.ApplyModifiedPropertiesWithoutUndo();
            ConfigureCustomerNpcSystem(population, storeMapRoot, customerPrefab, pedestrianPrefab, roster, productPrefab);
            return population;
        }

        private static void ConfigureCustomerNpcSystem(
            NpcPopulationController population,
            GameObject storeMapRoot,
            GameObject customerPrefab,
            GameObject pedestrianPrefab,
            NpcCharacterRoster roster,
            GameObject productPrefab)
        {
            if (population == null) return;

            Transform root = population.transform;
            bool isExpandedMap = storeMapRoot != null && storeMapRoot.transform.Find("Layout_Rebuilt_2026") != null;

            (string wpName, Vector3 pos, string shelfObjName)[] aisleSpecs = isExpandedMap
                ? new[]
                {
                    ("BrowseWaypoint_0", new Vector3(-3.25f, 0f, 2.60f), "Snack_Shelf"),
                    ("BrowseWaypoint_1", new Vector3(-0.75f, 0f, 2.60f), "Ramen_Shelf"),
                    ("BrowseWaypoint_2", new Vector3(1.75f, 0f, 2.60f), "DailyGoods_Shelf"),
                    ("BrowseWaypoint_3", new Vector3(4.20f, 0f, 2.60f), "IceCream_Freezer")
                }
                : new[]
                {
                    ("BrowseWaypoint_0", new Vector3(-2.90f, 0f, 0.65f), "Snack_Shelf"),
                    ("BrowseWaypoint_1", new Vector3(-0.90f, 0f, 0.65f), "Ramen_Shelf"),
                    ("BrowseWaypoint_2", new Vector3(1.15f, 0f, 0.65f), "DailyGoods_Shelf"),
                    ("BrowseWaypoint_3", new Vector3(2.90f, 0f, 0.65f), "IceCream_Freezer")
                };

            Transform[] browsingWaypoints = new Transform[aisleSpecs.Length];
            for (int i = 0; i < aisleSpecs.Length; i++)
            {
                Transform wp = FindOrCreateWaypoint(root, aisleSpecs[i].wpName, aisleSpecs[i].pos);
                OrientWaypointTowardObject(wp, storeMapRoot, aisleSpecs[i].shelfObjName, Vector3.forward);
                browsingWaypoints[i] = wp;
            }

            SyncUnifiedCheckoutWaypoints(root, out Transform checkoutLookWp, out Transform checkoutItemSpotWp);
            GameObject employeeObj = GameObject.Find("Demo_Employee_NPC");
            GameObject playerObj = GameObject.Find("PlayerRig");

            SerializedObject popSo = new SerializedObject(population);
            SetObjProp(popSo, "customerPrefab", customerPrefab);
            SetObjProp(popSo, "pedestrianPrefab", pedestrianPrefab);
            if (roster != null) SetObjProp(popSo, "characterRoster", roster);
            if (productPrefab != null) SetObjProp(popSo, "productPrefab", productPrefab);
            SetObjProp(popSo, "checkoutLookTarget", checkoutLookWp);
            SetObjProp(popSo, "checkoutItemSpot", checkoutItemSpotWp);
            if (employeeObj != null) SetObjProp(popSo, "employeeQuestionTarget", employeeObj.transform);
            if (playerObj != null) SetObjProp(popSo, "playerQuestionTarget", playerObj.transform);

            SetFloatProp(popSo, "browseDuration", 1.0f);
            SetFloatProp(popSo, "hesitationMinSeconds", 2.0f);
            SetFloatProp(popSo, "hesitationMaxSeconds", 4.0f);
            SetFloatProp(popSo, "customerRunChance", 0.3f);
            SetFloatProp(popSo, "pedestrianRunChance", 0.3f);

            ApplyDoubledCustomerPopulationConfig(popSo, root);

            SerializedProperty browseProp = popSo.FindProperty("browsingWaypoints");
            if (browseProp != null)
            {
                browseProp.arraySize = browsingWaypoints.Length;
                for (int i = 0; i < browsingWaypoints.Length; i++)
                {
                    browseProp.GetArrayElementAtIndex(i).objectReferenceValue = browsingWaypoints[i];
                }
            }

            popSo.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void ApplyDoubledCustomerPopulationConfig(SerializedObject popSo, Transform npcRoot)
        {
            if (popSo == null || npcRoot == null) return;

            SerializedProperty slotsProp = popSo.FindProperty("queueSlots");
            if (slotsProp != null)
            {
                slotsProp.arraySize = UnifiedCheckoutQueueSlotCount;
                for (int i = 0; i < UnifiedCheckoutQueueSlotCount; i++)
                {
                    Transform slot = FindOrCreateWaypoint(
                        npcRoot,
                        $"QueueSlot_{i}",
                        new Vector3(UnifiedCheckoutPos.x + 1.10f + i * 1.00f, 0f, UnifiedCheckoutPos.z));
                    slotsProp.GetArrayElementAtIndex(i).objectReferenceValue = slot;
                }
            }

            SerializedProperty maxPopProp = popSo.FindProperty("maxPopulation");
            if (maxPopProp != null) maxPopProp.intValue = UnifiedCheckoutQueueSlotCount;

            SetFloatProp(popSo, "spawnInterval", 0.65f);

            SerializedProperty dayPopProp = popSo.FindProperty("dayPopulations");
            if (dayPopProp != null)
            {
                (int day, int customers, int pedestrians)[] doubledSpecs =
                {
                    (1, 4, 2),
                    (2, 6, 4),
                    (3, 8, 6)
                };
                dayPopProp.arraySize = doubledSpecs.Length;
                for (int i = 0; i < doubledSpecs.Length; i++)
                {
                    SerializedProperty entry = dayPopProp.GetArrayElementAtIndex(i);
                    SerializedProperty d = entry.FindPropertyRelative("day");
                    SerializedProperty c = entry.FindPropertyRelative("customers");
                    SerializedProperty p = entry.FindPropertyRelative("pedestrians");
                    if (d != null) d.intValue = doubledSpecs[i].day;
                    if (c != null) c.intValue = doubledSpecs[i].customers;
                    if (p != null) p.intValue = doubledSpecs[i].pedestrians;
                }
            }
        }

        private static void SyncUnifiedCheckoutWaypoints(
            Transform root,
            out Transform checkoutLookWp,
            out Transform checkoutItemSpotWp)
        {
            Transform checkoutWp = FindOrCreateWaypoint(root, "Customer_Checkout", UnifiedCheckoutPos);
            checkoutWp.rotation = Quaternion.Euler(0f, 180f, 0f);

            for (int i = 0; i < UnifiedCheckoutQueueSlotCount; i++)
            {
                FindOrCreateWaypoint(
                    root,
                    $"QueueSlot_{i}",
                    new Vector3(UnifiedCheckoutPos.x + 1.10f + i * 1.00f, 0f, UnifiedCheckoutPos.z));
            }

            checkoutLookWp = FindOrCreateWaypoint(root, "Checkout_LookTarget", UnifiedCheckoutLookPos);
            checkoutItemSpotWp = FindOrCreateWaypoint(root, "Checkout_ItemSpot", UnifiedCheckoutItemSpotPos);
            checkoutItemSpotWp.rotation = Quaternion.identity;
            checkoutItemSpotWp.localScale = Vector3.one;
        }

        private static Transform FindOrCreateWaypoint(Transform parent, string waypointName, Vector3 worldPos)
        {
            Transform existing = parent.Find(waypointName);
            if (existing != null)
            {
                existing.position = worldPos;
                return existing;
            }

            return CreateEmptyWaypoint(parent, waypointName, worldPos);
        }

        private static void OrientWaypointTowardObject(
            Transform wp,
            GameObject storeMapRoot,
            string targetObjectName,
            Vector3 fallbackDir)
        {
            if (wp == null) return;

            Transform targetTr = null;
            if (storeMapRoot != null && !string.IsNullOrEmpty(targetObjectName))
            {
                Transform[] children = storeMapRoot.GetComponentsInChildren<Transform>(true);
                for (int i = 0; i < children.Length; i++)
                {
                    if (children[i] != null && children[i].name == targetObjectName)
                    {
                        targetTr = children[i];
                        break;
                    }
                }
            }

            if (targetTr == null && !string.IsNullOrEmpty(targetObjectName))
            {
                GameObject fallbackObj = GameObject.Find(targetObjectName);
                if (fallbackObj != null) targetTr = fallbackObj.transform;
            }

            Vector3 dir = fallbackDir;
            if (targetTr != null)
            {
                Renderer rend = targetTr.GetComponentInChildren<Renderer>();
                Vector3 targetPos = rend != null ? rend.bounds.center : targetTr.position;
                Vector3 candidate = targetPos - wp.position;
                candidate.y = 0f;
                if (candidate.sqrMagnitude > 0.0025f)
                {
                    dir = candidate;
                }
            }

            dir.y = 0f;
            if (dir.sqrMagnitude > 0.0025f)
            {
                wp.rotation = Quaternion.LookRotation(dir.normalized, Vector3.up);
            }
        }

        private static void SetFloatProp(SerializedObject so, string propName, float value)
        {
            SerializedProperty prop = so.FindProperty(propName);
            if (prop != null)
            {
                prop.floatValue = value;
            }
        }

        private static Transform CreateEmptyWaypoint(Transform parent, string waypointName, Vector3 worldPos)
        {
            GameObject marker = new GameObject(waypointName);
            marker.transform.SetParent(parent, false);
            marker.transform.position = worldPos;
            return marker.transform;
        }

        private static Transform CreateZoneMarker(Transform parent, string markerName, Vector3 pos, Vector3 propScale)
        {
            GameObject marker = new GameObject(markerName);
            marker.transform.SetParent(parent);
            marker.transform.position = new Vector3(pos.x, 1.0f, pos.z);

            GameObject prop = GameObject.CreatePrimitive(PrimitiveType.Cube);
            prop.name = markerName + "_Prop";
            prop.transform.SetParent(parent);
            prop.transform.position = new Vector3(pos.x, propScale.y * 0.5f, pos.z + 0.95f);
            prop.transform.localScale = propScale;

            return marker.transform;
        }

        private static GameObject CreatePanel(string name, Transform parent, Color color, Sprite sprite)
        {
            GameObject go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            Image img = go.GetComponent<Image>();

            bool isFullscreenOrFlat =
                name == "LobbyPanel" ||
                name == "PersonaSetupPanel" ||
                name == "CommandOverlay" ||
                name == "SettlementPanel" ||
                name == "EndingPanel" ||
                name == "PausePanel" ||
                name == "SettingsPanel" ||
                name == "CrosshairDot" ||
                name == "PortraitImage" ||
                name == "Fill" ||
                name.StartsWith("BrandStripe_") ||
                name.EndsWith("_Fill");

            bool isInputOrRecessed =
                name == "ReceiptBox" ||
                name == "CutscenePlaceholderBox" ||
                name == "EndingNarrativeBox" ||
                name == "PortraitFrameBorder" ||
                name.Contains("InputField");

            bool isTrack =
                name == "Background" ||
                name.EndsWith("_Track");

            if (name == "Handle" && _sliderHandleSprite != null)
            {
                img.sprite = _sliderHandleSprite;
                img.type = Image.Type.Simple;
                img.preserveAspect = true;
            }
            else if (isFullscreenOrFlat)
            {
                img.sprite = sprite;
                img.type = Image.Type.Simple;
            }
            else if (isInputOrRecessed && _inputBoxSprite != null)
            {
                img.sprite = _inputBoxSprite;
                img.type = Image.Type.Sliced;
                img.pixelsPerUnitMultiplier = 2.4f;
            }
            else if (isTrack && _barTrackSprite != null)
            {
                img.sprite = _barTrackSprite;
                img.type = Image.Type.Sliced;
                img.pixelsPerUnitMultiplier = 3.2f;
            }
            else if (_panelCardSprite != null)
            {
                img.sprite = _panelCardSprite;
                img.type = Image.Type.Sliced;
                img.pixelsPerUnitMultiplier = 2.2f;
            }
            else
            {
                img.sprite = sprite;
            }

            img.color = color;
            return go;
        }

        private static Text CreateText(
            string name,
            Transform parent,
            Font font,
            string content,
            int fontSize,
            FontStyle style,
            Color color,
            TextAnchor alignment)
        {
            GameObject go = new GameObject(name, typeof(RectTransform), typeof(Text));
            go.transform.SetParent(parent, false);
            Text txt = go.GetComponent<Text>();
            txt.font = font;
            txt.text = content;
            txt.fontSize = fontSize;
            txt.fontStyle = style == FontStyle.Bold
                ? FontStyle.Normal
                : (style == FontStyle.BoldAndItalic ? FontStyle.Italic : style);
            txt.color = color;
            txt.alignment = alignment;
            txt.horizontalOverflow = HorizontalWrapMode.Wrap;
            txt.verticalOverflow = VerticalWrapMode.Overflow;
            return txt;
        }

        private static Button CreateButton(
            string name,
            Transform parent,
            Font font,
            Sprite sprite,
            string label,
            int fontSize,
            Color bgColor,
            Color textColor)
        {
            GameObject go = CreatePanel(name, parent, bgColor, sprite);
            Image btnImg = go.GetComponent<Image>();
            if (_buttonDepthSprite != null)
            {
                btnImg.sprite = _buttonDepthSprite;
                btnImg.type = Image.Type.Sliced;
                btnImg.pixelsPerUnitMultiplier = 2.2f;
            }

            Button btn = go.AddComponent<Button>();
            ColorBlock cb = btn.colors;
            cb.normalColor = Color.white;
            cb.highlightedColor = new Color(1.12f, 1.12f, 1.12f, 1f);
            cb.pressedColor = new Color(0.84f, 0.84f, 0.84f, 1f);
            cb.selectedColor = Color.white;
            btn.colors = cb;

            Text txt = CreateText("Label", go.transform, font, label, fontSize, FontStyle.Bold, textColor, TextAnchor.MiddleCenter);
            StretchFull(txt.rectTransform);
            txt.rectTransform.anchoredPosition = new Vector2(0f, 2f);
            return btn;
        }

        private static Button CreateTransparentTextButton(
            string name,
            Transform parent,
            Font font,
            string label,
            int fontSize,
            Color normalTextColor,
            Color highlightedTextColor,
            TextAnchor alignment)
        {
            GameObject go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);

            Image hitAreaImg = go.GetComponent<Image>();
            hitAreaImg.sprite = null;
            hitAreaImg.color = new Color(1f, 1f, 1f, 0f);
            hitAreaImg.raycastTarget = true;

            Text txt = CreateText("Label", go.transform, font, label, fontSize, FontStyle.Bold, Color.white, alignment);
            txt.raycastTarget = false;
            StretchFull(txt.rectTransform);

            Outline outline = txt.gameObject.AddComponent<Outline>();
            outline.effectColor = new Color(0f, 0f, 0f, 0.65f);
            outline.effectDistance = new Vector2(1.2f, -1.2f);

            Button btn = go.AddComponent<Button>();
            btn.targetGraphic = txt;
            ColorBlock cb = btn.colors;
            cb.normalColor = normalTextColor;
            cb.highlightedColor = highlightedTextColor;
            cb.pressedColor = new Color(normalTextColor.r * 0.72f, normalTextColor.g * 0.72f, normalTextColor.b * 0.72f, 1f);
            cb.selectedColor = normalTextColor;
            cb.disabledColor = new Color(0.6f, 0.6f, 0.6f, 0.5f);
            cb.colorMultiplier = 1f;
            cb.fadeDuration = 0.08f;
            btn.colors = cb;

            return btn;
        }

        private static void StretchFull(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = Vector2.zero;
            rt.sizeDelta = Vector2.zero;
        }

        private static void SetRect(
            RectTransform rt,
            Vector2 anchorMin,
            Vector2 anchorMax,
            Vector2 pivot,
            Vector2 anchoredPos,
            Vector2 sizeDelta)
        {
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.pivot = pivot;
            rt.anchoredPosition = anchoredPos;
            rt.sizeDelta = sizeDelta;
        }
    }
}
