using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.InputSystem;
using GameNetcodeStuff;
using System.Collections.Generic;
using System.Collections;
using System.Reflection;
using UnityEngine.AI;

namespace ChartersMap
{
    [BepInPlugin(ModGuid, ModName, ModVersion)]
    public class Plugin : BaseUnityPlugin
    {
        private const string ModGuid = "dottore.chartersmap";
        private const string ModName = "ChartersMap";
        private const string ModVersion = "1.0.1";

        internal static Plugin Instance;
        internal static ManualLogSource Log;

        internal static ConfigEntry<bool> ShowMap;
        internal static ConfigEntry<bool> ShowMenu;
        internal static ConfigEntry<bool> ShowRouteOverlay;
        internal static ConfigEntry<bool> PersonalViewMode;
        internal static ConfigEntry<bool> AutoRotate;

        internal static ConfigEntry<float> MapSize;
        internal static ConfigEntry<float> MapX;
        internal static ConfigEntry<float> MapY;
        internal static ConfigEntry<float> MapZoom;

        private Harmony harmony;

        private void Awake()
        {
            Instance = this;
            Log = Logger;

            ShowMap = Config.Bind("Map", "ShowMap", true, "Show or hide the minimap.");
            ShowMenu = Config.Bind("Menu", "ShowMenu", false, "Show or hide the ChartersMap menu.");
            ShowRouteOverlay = Config.Bind("Map", "ShowOutdoorOverlay", true, "Show ChartersMap route lines and markers.");
            PersonalViewMode = Config.Bind("Map", "PersonalViewMode", false, "Map follows you without breaking multiplayer teleporters.");
            AutoRotate = Config.Bind("Map", "AutoRotate", false, "Rotate the minimap with the player.");

            MapSize = Config.Bind("Map", "MapSize", 240f, "Minimap size.");
            MapX = Config.Bind("Map", "MapX", -25f, "Minimap X position from top-right.");
            MapY = Config.Bind("Map", "MapY", -25f, "Minimap Y position from top-right.");
            MapZoom = Config.Bind("Map", "MapZoom", 19.7f, "Minimap camera orthographic zoom.");

            harmony = new Harmony(ModGuid);

            ChartersMapRuntime.InitReflection();

            PatchMethod(typeof(PlayerControllerB), "ConnectClientToPlayerObject", typeof(ChartersMapPatches), "AfterPlayerConnect");
            PatchMethod(typeof(ManualCameraRenderer), "Update", typeof(ChartersMapPatches), "AfterManualCameraUpdate");
            PatchMethod(typeof(ManualCameraRenderer), "LateUpdate", typeof(ChartersMapPatches), "AfterManualCameraLateUpdate");

            PatchPrefixMethod(typeof(ManualCameraRenderer), "updateMapTarget", typeof(ChartersMapPatches), "BeforeMapTargetUpdate");
            PatchMethod(typeof(ManualCameraRenderer), "updateMapTarget", typeof(ChartersMapPatches), "AfterMapTargetUpdate");

            PatchPrefixMethod(typeof(ShipTeleporter), "beamUpPlayer", typeof(ChartersMapPatches), "BeforeTeleporterBeamUp");
            PatchPrefixMethod(typeof(ShipTeleporter), "SetPlayerTeleporterId", typeof(ChartersMapPatches), "BeforeTeleporterSetPlayerId");

            PatchMethod(typeof(EntranceTeleport), "TeleportPlayer", typeof(ChartersMapPatches), "AfterEntranceTeleport");

            GameObject runnerObject = new GameObject("ChartersMap_RuntimeRunner");
            DontDestroyOnLoad(runnerObject);
            runnerObject.hideFlags = HideFlags.HideAndDontSave;
            runnerObject.AddComponent<ChartersMapRunner>();

            Logger.LogInfo("ChartersMap loaded. Version " + ModVersion);
        }

        private void PatchMethod(System.Type targetType, string targetMethodName, System.Type patchType, string patchMethodName)
        {
            MethodInfo target = AccessTools.Method(targetType, targetMethodName);
            MethodInfo postfix = AccessTools.Method(patchType, patchMethodName);

            if (target != null && postfix != null)
            {
                harmony.Patch(target, postfix: new HarmonyMethod(postfix));
            }
        }

        private void PatchPrefixMethod(System.Type targetType, string targetMethodName, System.Type patchType, string patchMethodName)
        {
            MethodInfo target = AccessTools.Method(targetType, targetMethodName);
            MethodInfo prefix = AccessTools.Method(patchType, patchMethodName);

            if (target != null && prefix != null)
            {
                harmony.Patch(target, prefix: new HarmonyMethod(prefix));
            }
        }

        private void OnDestroy()
        {
            if (harmony != null)
            {
                harmony.UnpatchSelf();
            }

            ChartersMapRuntime.Destroy();
        }

        internal static void SaveSettings()
        {
            if (Instance != null)
            {
                Instance.Config.Save();
            }
        }
    }

    public class ChartersMapRunner : MonoBehaviour
    {
        private bool loggedStart;

        private void Start()
        {
            if (!loggedStart && Plugin.Log != null)
            {
                Plugin.Log.LogInfo("ChartersMapRunner Start ran.");
                loggedStart = true;
            }
        }

        private void Update()
        {
            ChartersMapRuntime.Tick("RunnerUpdate");
        }
    }

    internal static class ChartersMapPatches
    {
        private static bool BeforeMapTargetUpdate(int setRadarTargetIndex, ManualCameraRenderer __instance, ref int ___targetTransformIndex, ref IEnumerator __result)
        {
            return ChartersMapRuntime.BeforeMapTargetUpdate(setRadarTargetIndex, __instance, ref ___targetTransformIndex, ref __result);
        }

        private static void BeforeTeleporterBeamUp()
        {
            ChartersMapRuntime.BeforeTeleporterBeamUp();
        }

        private static void BeforeTeleporterSetPlayerId()
        {
            ChartersMapRuntime.AfterTeleporterSetPlayerId();
        }

        private static void AfterEntranceTeleport(EntranceTeleport __instance)
        {
            ChartersMapRuntime.AfterEntranceTeleport(__instance);
        }

        private static void AfterPlayerConnect()
        {
            ChartersMapRuntime.Tick("PlayerConnectPatch");
        }

        private static void AfterManualCameraUpdate(ManualCameraRenderer __instance)
        {
            ChartersMapRuntime.KeepMapCameraAlive(__instance);
        }

        private static void AfterManualCameraLateUpdate(ManualCameraRenderer __instance)
        {
            ChartersMapRuntime.KeepMapCameraAlive(__instance);
        }

        private static void AfterMapTargetUpdate(ManualCameraRenderer __instance)
        {
            ChartersMapRuntime.KeepMapCameraAlive(__instance);
        }
    }

    internal static class ChartersMapRuntime
    {
        private static GameObject canvasObject;
        private static Canvas canvas;
        private static CanvasScaler canvasScaler;

        private static GameObject mapPanelObject;
        private static GameObject mapMaskObject;
        private static GameObject mapImageObject;
        private static GameObject menuObject;
        private static GameObject routeOverlayObject;
        private static GameObject compassArrowObject;

        private static RectTransform mapPanelRect;
        private static RectTransform routeOverlayRect;
        private static RectTransform compassArrowRect;

        private static RawImage mapImage;
        private static Image mapBackground;
        private static Text titleText;
        private static Text statusText;
        private static Text menuText;

        private static Font uiFont;
        private static Sprite whiteSprite;

        private static readonly List<GameObject> routeMarkers = new List<GameObject>();
        private static readonly List<GameObject> routeLines = new List<GameObject>();
        private static readonly List<EntranceTeleport> cachedEntrances = new List<EntranceTeleport>();

        private static Dictionary<int, Vector3[]> navPaths = new Dictionary<int, Vector3[]>();
        private static Dictionary<int, float> navPathTimers = new Dictionary<int, float>();

        private static readonly Dictionary<int, bool> previousInsideFactoryByPlayer = new Dictionary<int, bool>();
        private static readonly Dictionary<int, Vector3> previousOutsidePositionByPlayer = new Dictionary<int, Vector3>();
        private static readonly Dictionary<int, Vector3> mainEntranceInsideAnchorByPlayer = new Dictionary<int, Vector3>();

        private static bool created;
        private static float nextEntranceCacheTime;
        private static Transform cachedElevatorButton = null;
        private static float nextElevatorCacheTime = 0f;
        private static int lastInputFrame = -1;

        private static MethodInfo updateMapTargetMethod;
        private static FieldInfo mapCameraField1;
        private static FieldInfo mapCameraField2;
        private static FieldInfo mapCameraField3;
        private static FieldInfo contourMapField;
        private static FieldInfo targetTransformIndexField;

        private static readonly Vector3 defaultMapCameraEulerAngles = new Vector3(90f, 315f, 0f);

        private static bool suppressTargetPatch = false;
        private static bool personalTargetApplied = false;
        private static int realTerminalTargetIndex = -1;

        internal static void InitReflection()
        {
            updateMapTargetMethod = AccessTools.Method(typeof(ManualCameraRenderer), "updateMapTarget");

            mapCameraField1 = AccessTools.Field(typeof(ManualCameraRenderer), "mapCamera");
            mapCameraField2 = AccessTools.Field(typeof(ManualCameraRenderer), "_mapCamera");
            mapCameraField3 = AccessTools.Field(typeof(ManualCameraRenderer), "camera");

            contourMapField = AccessTools.Field(typeof(ManualCameraRenderer), "contourMap");
            targetTransformIndexField = AccessTools.Field(typeof(ManualCameraRenderer), "targetTransformIndex");
        }

        internal static void Tick(string reason)
        {
            EnsureUi(reason);
            HandleInput();
            UpdatePlayerMainEntranceAnchors();

            ManualCameraRenderer mapScreen = StartOfRound.Instance?.mapScreen;
            if (mapScreen == null)
            {
                Refresh(reason);
                return;
            }

            if (!Plugin.ShowMap.Value)
            {
                Refresh(reason);
                return;
            }

            PlayerControllerB localPlayer = GetLocalPlayer();

            if (Plugin.PersonalViewMode.Value && localPlayer != null)
            {
                ForcePersonalTarget(mapScreen, localPlayer);
            }
            else if (personalTargetApplied)
            {
                RestoreRealTerminalTarget(mapScreen);
            }

            KeepMapCameraAlive(mapScreen);

            Camera renderCamera = GetCurrentMapCamera();
            if (renderCamera != null)
            {
                renderCamera.enabled = true;

                Light[] childLights = renderCamera.GetComponentsInChildren<Light>(true);
                foreach (Light l in childLights)
                {
                    if (l.name == "RadarCamNightVision")
                    {
                        l.cullingMask = renderCamera.cullingMask;
                        l.enabled = true;
                        break;
                    }
                }

                PlayerControllerB cameraTarget = Plugin.PersonalViewMode.Value && localPlayer != null
                    ? localPlayer
                    : (mapScreen.targetedPlayer ?? localPlayer);

                float targetZoom = Plugin.MapZoom.Value;
                if (Plugin.AutoRotate.Value)
                {
                    targetZoom *= 1.42f;
                }

                renderCamera.orthographicSize = targetZoom;

                if (Plugin.AutoRotate.Value && cameraTarget != null)
                {
                    renderCamera.transform.eulerAngles = new Vector3(
                        defaultMapCameraEulerAngles.x,
                        cameraTarget.transform.eulerAngles.y,
                        defaultMapCameraEulerAngles.z
                    );
                }
                else
                {
                    renderCamera.transform.eulerAngles = defaultMapCameraEulerAngles;
                }

                try
                {
                    renderCamera.Render();
                }
                catch
                {
                }

                Refresh(reason);
            }
            else
            {
                Refresh(reason);
            }
        }

        internal static bool BeforeMapTargetUpdate(int setRadarTargetIndex, ManualCameraRenderer renderer, ref int targetTransformIndex, ref IEnumerator result)
        {
            if (suppressTargetPatch || renderer == null)
            {
                return true;
            }

            realTerminalTargetIndex = setRadarTargetIndex;

            PlayerControllerB localPlayer = GetLocalPlayer();
            if (!Plugin.PersonalViewMode.Value || localPlayer == null)
            {
                personalTargetApplied = false;
                return true;
            }

            int localRadarIndex = GetRadarIndexForPlayer(localPlayer);
            if (localRadarIndex < 0)
            {
                return true;
            }

            SetMapTargetIndex(renderer, localRadarIndex, true);
            targetTransformIndex = localRadarIndex;
            personalTargetApplied = true;

            result = EmptyCoroutine();
            return false;
        }

        internal static void BeforeTeleporterBeamUp()
        {
            if (!Plugin.PersonalViewMode.Value || StartOfRound.Instance == null || StartOfRound.Instance.mapScreen == null)
            {
                return;
            }

            ManualCameraRenderer renderer = StartOfRound.Instance.mapScreen;

            if (realTerminalTargetIndex < 0)
            {
                realTerminalTargetIndex = GetTargetTransformIndex(renderer, -1);
            }

            if (realTerminalTargetIndex >= 0)
            {
                suppressTargetPatch = true;
                SetMapTargetIndex(renderer, realTerminalTargetIndex, false);
                suppressTargetPatch = false;
            }
        }

        internal static void AfterTeleporterSetPlayerId()
        {
            if (!Plugin.PersonalViewMode.Value || StartOfRound.Instance == null || StartOfRound.Instance.mapScreen == null)
            {
                return;
            }

            PlayerControllerB localPlayer = GetLocalPlayer();
            if (localPlayer != null)
            {
                ForcePersonalTarget(StartOfRound.Instance.mapScreen, localPlayer);
            }
        }

        internal static void AfterEntranceTeleport(EntranceTeleport entrance)
        {
            if (entrance == null)
            {
                return;
            }

            PlayerControllerB localPlayer = GetLocalPlayer();
            if (localPlayer == null)
            {
                return;
            }

            int entranceId = GetIntMember(entrance, "entranceId", 0);
            if (entranceId != 0)
            {
                return;
            }

            bool usedOutsideEntrance = GetBoolMember(entrance, "isEntranceToBuilding", true);
            if (!usedOutsideEntrance)
            {
                return;
            }

            int key = GetPlayerKey(localPlayer);
            if (key < 0)
            {
                return;
            }

            mainEntranceInsideAnchorByPlayer[key] = localPlayer.transform.position;
            previousInsideFactoryByPlayer[key] = true;
        }

        private static IEnumerator EmptyCoroutine()
        {
            yield break;
        }

        private static void ForcePersonalTarget(ManualCameraRenderer renderer, PlayerControllerB localPlayer)
        {
            if (renderer == null || localPlayer == null)
            {
                return;
            }

            if (!personalTargetApplied)
            {
                int currentIndex = GetTargetTransformIndex(renderer, -1);
                if (currentIndex >= 0)
                {
                    realTerminalTargetIndex = currentIndex;
                }
            }

            int localRadarIndex = GetRadarIndexForPlayer(localPlayer);
            if (localRadarIndex < 0)
            {
                return;
            }

            suppressTargetPatch = true;
            SetMapTargetIndex(renderer, localRadarIndex, true);
            suppressTargetPatch = false;

            personalTargetApplied = true;
        }

        private static void RestoreRealTerminalTarget(ManualCameraRenderer renderer)
        {
            if (renderer == null)
            {
                return;
            }

            if (realTerminalTargetIndex >= 0)
            {
                suppressTargetPatch = true;
                SetMapTargetIndex(renderer, realTerminalTargetIndex, false);
                suppressTargetPatch = false;
            }

            personalTargetApplied = false;
        }

        private static int GetRadarIndexForPlayer(PlayerControllerB player)
        {
            if (player == null || StartOfRound.Instance == null || StartOfRound.Instance.mapScreen == null)
            {
                return -1;
            }

            IList radarTargets = StartOfRound.Instance.mapScreen.radarTargets as IList;
            if (radarTargets == null)
            {
                return -1;
            }

            for (int i = 0; i < radarTargets.Count; i++)
            {
                Transform targetTransform = GetRadarTargetTransform(radarTargets[i]);
                if (targetTransform == null)
                {
                    continue;
                }

                PlayerControllerB targetPlayer = targetTransform.gameObject.GetComponent<PlayerControllerB>();
                if (targetPlayer == player)
                {
                    return i;
                }
            }

            return -1;
        }

        private static Transform GetRadarTargetTransform(object radarTarget)
        {
            if (radarTarget == null)
            {
                return null;
            }

            if (radarTarget is Transform)
            {
                return (Transform)radarTarget;
            }

            try
            {
                FieldInfo transformField = AccessTools.Field(radarTarget.GetType(), "transform");
                if (transformField != null)
                {
                    return transformField.GetValue(radarTarget) as Transform;
                }

                PropertyInfo transformProperty = AccessTools.Property(radarTarget.GetType(), "transform");
                if (transformProperty != null)
                {
                    return transformProperty.GetValue(radarTarget, null) as Transform;
                }
            }
            catch
            {
            }

            return null;
        }

        private static string GetRadarTargetName(object radarTarget)
        {
            if (radarTarget == null)
            {
                return "";
            }

            try
            {
                FieldInfo nameField = AccessTools.Field(radarTarget.GetType(), "name");
                if (nameField != null)
                {
                    object value = nameField.GetValue(radarTarget);
                    if (value != null)
                    {
                        return value.ToString();
                    }
                }

                PropertyInfo nameProperty = AccessTools.Property(radarTarget.GetType(), "name");
                if (nameProperty != null)
                {
                    object value = nameProperty.GetValue(radarTarget, null);
                    if (value != null)
                    {
                        return value.ToString();
                    }
                }
            }
            catch
            {
            }

            Transform targetTransform = GetRadarTargetTransform(radarTarget);
            return targetTransform != null ? targetTransform.name : "";
        }

        private static bool SetMapTargetIndex(ManualCameraRenderer renderer, int targetIndex, bool markPersonalView)
        {
            if (renderer == null)
            {
                return false;
            }

            IList radarTargets = renderer.radarTargets as IList;
            if (radarTargets == null || targetIndex < 0 || targetIndex >= radarTargets.Count)
            {
                return false;
            }

            object radarTarget = radarTargets[targetIndex];
            Transform targetTransform = GetRadarTargetTransform(radarTarget);
            if (targetTransform == null)
            {
                return false;
            }

            PlayerControllerB targetPlayer = targetTransform.gameObject.GetComponent<PlayerControllerB>();

            SetTargetTransformIndex(renderer, targetIndex);

            if (targetPlayer != null)
            {
                renderer.targetedPlayer = targetPlayer;
            }

            if (StartOfRound.Instance != null && StartOfRound.Instance.mapScreenPlayerName != null)
            {
                string prefix = markPersonalView ? "*" : "";
                StartOfRound.Instance.mapScreenPlayerName.text = prefix + GetRadarTargetName(radarTarget);
            }

            return true;
        }

        private static void EnsureUi(string reason)
        {
            if (created && canvasObject != null)
            {
                return;
            }

            uiFont = Resources.GetBuiltinResource<Font>("Arial.ttf");
            whiteSprite = CreateSprite(Color.white);

            canvasObject = new GameObject("ChartersMap_Canvas");
            UnityEngine.Object.DontDestroyOnLoad(canvasObject);
            canvasObject.hideFlags = HideFlags.HideAndDontSave;

            canvas = canvasObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 32767;

            canvasScaler = canvasObject.AddComponent<CanvasScaler>();
            canvasScaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            canvasScaler.referenceResolution = new Vector2(1920f, 1080f);

            CreateMapPanel();
            CreateRouteOverlay();
            CreateCompassArrow();
            CreateMenuPanel();

            created = true;
        }

        private static void CreateMapPanel()
        {
            mapPanelObject = new GameObject("ChartersMap_MapPanel");
            mapPanelObject.transform.SetParent(canvasObject.transform, false);

            mapBackground = mapPanelObject.AddComponent<Image>();
            mapBackground.sprite = whiteSprite;
            mapBackground.color = new Color(0f, 0f, 0f, 0.78f);

            mapPanelRect = mapPanelObject.GetComponent<RectTransform>();
            mapPanelRect.anchorMin = new Vector2(1f, 1f);
            mapPanelRect.anchorMax = new Vector2(1f, 1f);
            mapPanelRect.pivot = new Vector2(1f, 1f);

            mapMaskObject = new GameObject("ChartersMap_MapMask");
            mapMaskObject.transform.SetParent(mapPanelObject.transform, false);

            RectTransform maskRect = mapMaskObject.AddComponent<RectTransform>();
            maskRect.anchorMin = new Vector2(0f, 0f);
            maskRect.anchorMax = new Vector2(1f, 1f);
            maskRect.offsetMin = new Vector2(6f, 24f);
            maskRect.offsetMax = new Vector2(-6f, -24f);

            Image maskImage = mapMaskObject.AddComponent<Image>();
            maskImage.sprite = whiteSprite;

            Mask mapMask = mapMaskObject.AddComponent<Mask>();
            mapMask.showMaskGraphic = false;

            mapImageObject = new GameObject("ChartersMap_MapTexture");
            mapImageObject.transform.SetParent(mapMaskObject.transform, false);

            mapImage = mapImageObject.AddComponent<RawImage>();
            mapImage.color = Color.white;

            RectTransform imageRect = mapImageObject.GetComponent<RectTransform>();
            imageRect.anchorMin = new Vector2(0f, 0f);
            imageRect.anchorMax = new Vector2(1f, 1f);
            imageRect.offsetMin = Vector2.zero;
            imageRect.offsetMax = Vector2.zero;
            imageRect.pivot = new Vector2(0.5f, 0.5f);

            titleText = CreateText("ChartersMap_Title", mapPanelObject.transform, "ChartersMap", 14, TextAnchor.UpperCenter);
            RectTransform titleRect = titleText.GetComponent<RectTransform>();
            titleRect.anchorMin = new Vector2(0f, 1f);
            titleRect.anchorMax = new Vector2(1f, 1f);
            titleRect.pivot = new Vector2(0.5f, 1f);
            titleRect.anchoredPosition = new Vector2(0f, -4f);
            titleRect.sizeDelta = new Vector2(0f, 22f);

            statusText = CreateText("ChartersMap_Status", mapPanelObject.transform, "Booting...", 11, TextAnchor.LowerCenter);
            RectTransform statusRect = statusText.GetComponent<RectTransform>();
            statusRect.anchorMin = new Vector2(0f, 0f);
            statusRect.anchorMax = new Vector2(1f, 0f);
            statusRect.pivot = new Vector2(0.5f, 0f);
            statusRect.anchoredPosition = new Vector2(0f, 3f);
            statusRect.sizeDelta = new Vector2(0f, 20f);
        }

        private static void CreateRouteOverlay()
        {
            routeOverlayObject = new GameObject("ChartersMap_RouteOverlay");
            routeOverlayObject.transform.SetParent(mapMaskObject.transform, false);

            routeOverlayRect = routeOverlayObject.AddComponent<RectTransform>();
            routeOverlayRect.anchorMin = new Vector2(0f, 0f);
            routeOverlayRect.anchorMax = new Vector2(1f, 1f);
            routeOverlayRect.offsetMin = Vector2.zero;
            routeOverlayRect.offsetMax = Vector2.zero;
            routeOverlayRect.pivot = new Vector2(0.5f, 0.5f);

            routeOverlayObject.SetActive(false);
        }

        private static void CreateCompassArrow()
        {
            compassArrowObject = new GameObject("ChartersMap_CompassArrow");
            compassArrowObject.transform.SetParent(routeOverlayObject.transform, false);

            compassArrowRect = compassArrowObject.AddComponent<RectTransform>();
            compassArrowRect.anchorMin = new Vector2(0.5f, 0.5f);
            compassArrowRect.anchorMax = new Vector2(0.5f, 0.5f);
            compassArrowRect.pivot = new Vector2(0.5f, 0.5f);
            compassArrowRect.sizeDelta = new Vector2(24f, 24f);

            Text arrowText = compassArrowObject.AddComponent<Text>();
            arrowText.font = uiFont;
            arrowText.text = "▲";
            arrowText.fontSize = 24;
            arrowText.color = new Color(0.1f, 1f, 0.25f, 0.9f);
            arrowText.alignment = TextAnchor.MiddleCenter;

            compassArrowObject.SetActive(false);
        }

        private static void CreateMenuPanel()
        {
            menuObject = new GameObject("ChartersMap_Menu");
            menuObject.transform.SetParent(canvasObject.transform, false);

            Image menuBackground = menuObject.AddComponent<Image>();
            menuBackground.sprite = whiteSprite;
            menuBackground.color = new Color(0f, 0f, 0f, 0.88f);

            RectTransform menuRect = menuObject.GetComponent<RectTransform>();
            menuRect.anchorMin = new Vector2(1f, 1f);
            menuRect.anchorMax = new Vector2(1f, 1f);
            menuRect.pivot = new Vector2(1f, 1f);
            menuRect.anchoredPosition = new Vector2(-25f, -285f);
            menuRect.sizeDelta = new Vector2(390f, 280f);

            menuText = CreateText("ChartersMap_MenuText", menuObject.transform, "", 13, TextAnchor.UpperLeft);
            RectTransform textRect = menuText.GetComponent<RectTransform>();
            textRect.anchorMin = new Vector2(0f, 0f);
            textRect.anchorMax = new Vector2(1f, 1f);
            textRect.offsetMin = new Vector2(14f, 10f);
            textRect.offsetMax = new Vector2(-14f, -10f);

            menuObject.SetActive(false);
        }

        private static void HandleInput()
        {
            if (Time.frameCount == lastInputFrame)
            {
                return;
            }

            lastInputFrame = Time.frameCount;

            Keyboard keyboard = Keyboard.current;
            if (keyboard == null)
            {
                return;
            }

            if (keyboard.f1Key.wasPressedThisFrame)
            {
                Plugin.ShowMenu.Value = !Plugin.ShowMenu.Value;
                Plugin.SaveSettings();
            }

            if (keyboard.f2Key.wasPressedThisFrame)
            {
                Plugin.ShowMap.Value = !Plugin.ShowMap.Value;
                Plugin.SaveSettings();
            }

            if (keyboard.f3Key.wasPressedThisFrame)
            {
                Plugin.ShowRouteOverlay.Value = !Plugin.ShowRouteOverlay.Value;
                Plugin.SaveSettings();
            }

            if (keyboard.f4Key.wasPressedThisFrame)
            {
                Plugin.PersonalViewMode.Value = !Plugin.PersonalViewMode.Value;
                Plugin.SaveSettings();
            }

            if (keyboard.f5Key.wasPressedThisFrame)
            {
                Plugin.AutoRotate.Value = !Plugin.AutoRotate.Value;
                Plugin.SaveSettings();
            }

            Mouse mouse = Mouse.current;
            bool shiftHeld = keyboard.leftShiftKey.isPressed || keyboard.rightShiftKey.isPressed;
            if (shiftHeld && mouse != null)
            {
                float scrollY = mouse.scroll.ReadValue().y;
                if (Mathf.Abs(scrollY) > 0.01f)
                {
                    Plugin.MapZoom.Value = Mathf.Clamp(Plugin.MapZoom.Value - Mathf.Sign(scrollY) * 2f, 5f, 50f);
                    Plugin.SaveSettings();
                }
            }

            if (keyboard.equalsKey.wasPressedThisFrame || keyboard.numpadPlusKey.wasPressedThisFrame)
            {
                Plugin.MapSize.Value = Mathf.Clamp(Plugin.MapSize.Value + 20f, 120f, 520f);
                Plugin.SaveSettings();
            }

            if (keyboard.minusKey.wasPressedThisFrame || keyboard.numpadMinusKey.wasPressedThisFrame)
            {
                Plugin.MapSize.Value = Mathf.Clamp(Plugin.MapSize.Value - 20f, 120f, 520f);
                Plugin.SaveSettings();
            }
        }

        private static void Refresh(string reason)
        {
            if (!created || canvasObject == null)
            {
                return;
            }

            PlayerControllerB localPlayer = GetLocalPlayer();
            PlayerControllerB targetedPlayer = Plugin.PersonalViewMode.Value
                ? localPlayer
                : (StartOfRound.Instance?.mapScreen?.targetedPlayer ?? localPlayer);

            bool hasTarget = targetedPlayer != null;
            bool isInShip = IsPlayerInShip(targetedPlayer);
            bool isInsideFactory = IsPlayerInsideFactory(targetedPlayer);
            bool routeOverlayActive = Plugin.ShowRouteOverlay.Value && hasTarget && !isInShip;

            Texture texture = GetShipMapTexture();
            bool mapTextureReady = texture != null;

            mapPanelRect.anchoredPosition = new Vector2(Plugin.MapX.Value, Plugin.MapY.Value);
            mapPanelRect.sizeDelta = new Vector2(Plugin.MapSize.Value, Plugin.MapSize.Value);

            bool shouldShowPanel = Plugin.ShowMap.Value && (mapTextureReady || routeOverlayActive);
            mapPanelObject.SetActive(shouldShowPanel);

            if (!shouldShowPanel)
            {
                HideRouteObjects();

                if (compassArrowObject != null)
                {
                    compassArrowObject.SetActive(false);
                }

                return;
            }

            mapImageObject.SetActive(mapTextureReady);

            if (mapTextureReady)
            {
                mapImage.texture = texture;
                mapImage.color = Color.white;
            }
            else
            {
                mapImage.texture = null;
                mapImage.color = Color.clear;
            }

            if (mapImageObject != null)
            {
                mapImageObject.transform.localScale = Vector3.one;
                mapImageObject.transform.localEulerAngles = Vector3.zero;
            }

            if (routeOverlayObject != null)
            {
                routeOverlayObject.transform.localScale = Vector3.one;
                routeOverlayObject.transform.localEulerAngles = Vector3.zero;
            }

            if (routeOverlayActive)
            {
                routeOverlayObject.SetActive(true);
                DrawRouteOverlay(targetedPlayer, isInsideFactory);
            }
            else
            {
                HideRouteObjects();
                routeOverlayObject.SetActive(false);

                if (compassArrowObject != null)
                {
                    compassArrowObject.SetActive(false);
                }
            }

            titleText.text = "ChartersMap";

            if (isInShip)
            {
                statusText.text = "Ship monitor feed";
            }
            else if (isInsideFactory)
            {
                statusText.text = routeOverlayActive ? "Facility map + routes" : "Facility map";
            }
            else
            {
                statusText.text = routeOverlayActive ? "Outdoor map + routes" : "Outdoor map";
            }

            if (menuObject != null && Plugin.ShowMenu.Value)
            {
                menuObject.SetActive(true);
                menuText.text =
                    "ChartersMap Settings\n\n" +
                    "F1 - Open/close menu\n" +
                    "F2 - Toggle map: " + OnOff(Plugin.ShowMap.Value) + "\n" +
                    "F3 - Route overlay: " + OnOff(Plugin.ShowRouteOverlay.Value) + "\n" +
                    "F4 - Personal View Mode: " + OnOff(Plugin.PersonalViewMode.Value) + "\n" +
                    "F5 - Map Spin (AutoRotate): " + OnOff(Plugin.AutoRotate.Value) + "\n" +
                    "Shift + Scroll - Zoom In/Out\n" +
                    "+ - - Increase/Decrease UI Size";
            }
            else if (menuObject != null)
            {
                menuObject.SetActive(false);
            }
        }

        private static bool TransformChainContains(Transform t, string keyword)
        {
            keyword = keyword.ToLower();

            while (t != null)
            {
                if (t.name != null && t.name.ToLower().Contains(keyword))
                {
                    return true;
                }

                t = t.parent;
            }

            return false;
        }

        private static Transform GetElevatorButton()
        {
            if (Time.time < nextElevatorCacheTime && cachedElevatorButton != null)
            {
                return cachedElevatorButton;
            }

            nextElevatorCacheTime = Time.time + 5f;
            cachedElevatorButton = null;

            InteractTrigger[] triggers = UnityEngine.Object.FindObjectsOfType<InteractTrigger>();
            foreach (var trigger in triggers)
            {
                if (trigger == null || trigger.transform == null)
                {
                    continue;
                }

                string tip = trigger.hoverTip != null ? trigger.hoverTip.ToLower() : "";
                string path = GetTransformPath(trigger.transform).ToLower();

                if (path.Contains("teleporter") || tip.Contains("glass"))
                {
                    continue;
                }

                if (tip.Contains("elevator") ||
                    tip.Contains("lift") ||
                    path.Contains("elevator") ||
                    path.Contains("lift"))
                {
                    cachedElevatorButton = trigger.transform;
                    return cachedElevatorButton;
                }
            }

            return null;
        }

        private static bool TryGetNearbyInsideMainExitTarget(Vector3 playerPosition, out Vector3 targetPos, out int targetObjectId)
        {
            targetPos = Vector3.zero;
            targetObjectId = 0;

            CacheEntrancesIfNeeded();

            bool found = false;
            float bestScore = float.MaxValue;

            for (int i = 0; i < cachedEntrances.Count; i++)
            {
                EntranceTeleport entrance = cachedEntrances[i];
                if (entrance == null || !entrance.gameObject.activeInHierarchy)
                {
                    continue;
                }

                int entranceId = GetIntMember(entrance, "entranceId", 0);
                if (entranceId != 0)
                {
                    continue;
                }

                float distance = Vector3.Distance(playerPosition, entrance.transform.position);
                if (distance > 30f)
                {
                    continue;
                }

                bool isEntranceToBuilding = GetBoolMember(entrance, "isEntranceToBuilding", true);
                float score = distance;

                if (!isEntranceToBuilding)
                {
                    score -= 8f;
                }

                string path = GetTransformPath(entrance.transform).ToLower();
                if (path.Contains("entranceteleporta") || path.Contains("entrance teleport a"))
                {
                    score -= 5f;
                }

                if (score < bestScore)
                {
                    bestScore = score;
                    targetPos = entrance.transform.position;
                    targetObjectId = entrance.GetInstanceID();
                    found = true;
                }
            }

            InteractTrigger[] triggers = UnityEngine.Object.FindObjectsOfType<InteractTrigger>();
            if (triggers != null)
            {
                for (int i = 0; i < triggers.Length; i++)
                {
                    InteractTrigger trigger = triggers[i];
                    if (trigger == null || trigger.transform == null || !trigger.gameObject.activeInHierarchy)
                    {
                        continue;
                    }

                    string tip = trigger.hoverTip != null ? trigger.hoverTip.ToLower() : "";
                    string path = GetTransformPath(trigger.transform).ToLower();

                    if (tip.Contains("fire") || path.Contains("fire") ||
                        tip.Contains("elevator") || path.Contains("elevator") ||
                        tip.Contains("lift") || path.Contains("lift"))
                    {
                        continue;
                    }

                    bool looksLikeMainExit =
                        tip.Contains("exit") ||
                        tip.Contains("leave") ||
                        tip.Contains("enter") ||
                        tip.Contains("entrance") ||
                        path.Contains("entranceteleporta") ||
                        path.Contains("entrance teleport a") ||
                        path.Contains("main entrance") ||
                        path.Contains("mainexit") ||
                        path.Contains("main exit");

                    if (!looksLikeMainExit)
                    {
                        continue;
                    }

                    float distance = Vector3.Distance(playerPosition, trigger.transform.position);
                    if (distance > 30f)
                    {
                        continue;
                    }

                    float score = distance + 2f;

                    if (tip.Contains("exit") || tip.Contains("leave"))
                    {
                        score -= 10f;
                    }

                    if (path.Contains("entranceteleporta") || path.Contains("entrance teleport a"))
                    {
                        score -= 8f;
                    }

                    if (score < bestScore)
                    {
                        bestScore = score;
                        targetPos = trigger.transform.position;
                        targetObjectId = trigger.GetInstanceID();
                        found = true;
                    }
                }
            }

            return found;
        }

        private static void DrawRouteOverlay(PlayerControllerB targetPlayer, bool isInsideFactory)
        {
            HideRouteObjects();

            if (targetPlayer == null)
            {
                return;
            }

            CacheEntrancesIfNeeded();

            Vector3 playerPosition = targetPlayer.transform.position;
            Vector2 playerOverlayPosition = GetRouteTargetPosition(playerPosition);

            AddRouteMarker(playerOverlayPosition, new Color(0.25f, 0.55f, 1f, 1f), 13f, "");

            if (!isInsideFactory)
            {
                DrawShipMarker(playerPosition, playerOverlayPosition);
            }
            else
            {
                if (compassArrowObject != null)
                {
                    compassArrowObject.SetActive(false);
                }
            }

            DrawEntranceMarkers(targetPlayer, playerPosition, playerOverlayPosition, isInsideFactory);
        }

        private static void DrawNavMeshRoute(int routeId, Vector3 playerPos, Vector3 targetPos, Color lineColor, Color markerColor, string label)
        {
            if (!navPathTimers.ContainsKey(routeId) || Time.time - navPathTimers[routeId] > 0.5f)
            {
                NavMeshPath path = new NavMeshPath();
                Vector3 start = playerPos;
                Vector3 end = targetPos;

                if (NavMesh.SamplePosition(playerPos, out NavMeshHit hitStart, 10f, NavMesh.AllAreas))
                {
                    start = hitStart.position;
                }

                if (NavMesh.SamplePosition(targetPos, out NavMeshHit hitEnd, 10f, NavMesh.AllAreas))
                {
                    end = hitEnd.position;
                }

                bool pathCalculated = NavMesh.CalculatePath(start, end, NavMesh.AllAreas, path);

                if (pathCalculated && path.corners.Length > 0)
                {
                    navPaths[routeId] = path.corners;
                }
                else
                {
                    navPaths[routeId] = new Vector3[0];
                }

                navPathTimers[routeId] = Time.time;
            }

            Vector3[] corners = navPaths.ContainsKey(routeId) ? navPaths[routeId] : new Vector3[0];

            if (corners.Length > 1)
            {
                Vector2 prevPoint = GetRouteTargetPosition(corners[0]);

                for (int i = 1; i < corners.Length; i++)
                {
                    Vector2 nextPoint = GetRouteTargetPosition(corners[i]);
                    AddRouteLine(prevPoint, nextPoint, lineColor, 2f);
                    prevPoint = nextPoint;
                }
            }

            Vector2 finalTarget = GetRouteTargetPosition(targetPos);
            finalTarget = ClampToRouteOverlay(finalTarget);
            AddRouteMarker(finalTarget, markerColor, 14f, label);
        }

        private static void DrawShipMarker(Vector3 playerPosition, Vector2 playerOverlayPosition)
        {
            if (StartOfRound.Instance == null || StartOfRound.Instance.elevatorTransform == null)
            {
                return;
            }

            Vector3 shipPos = StartOfRound.Instance.elevatorTransform.position;

            DrawNavMeshRoute(
                -1,
                playerPosition,
                shipPos,
                new Color(0.1f, 1f, 0.25f, 0.55f),
                new Color(0.1f, 1f, 0.25f, 1f),
                "S"
            );

            if (compassArrowObject != null && compassArrowRect != null)
            {
                compassArrowObject.SetActive(true);

                Vector2 shipViewport = GetRouteTargetPosition(shipPos);
                Vector2 diff = shipViewport - playerOverlayPosition;

                float angle = Mathf.Atan2(diff.y, diff.x) * Mathf.Rad2Deg;

                Vector2 arrowOffset = diff.normalized * 35f;
                if (diff.magnitude < 0.1f)
                {
                    arrowOffset = Vector2.zero;
                }

                compassArrowRect.anchoredPosition = playerOverlayPosition + arrowOffset;
                compassArrowRect.localEulerAngles = new Vector3(0f, 0f, angle - 90f);
            }
        }

        private static int GetPlayerKey(PlayerControllerB player)
        {
            if (player == null)
            {
                return -1;
            }

            try
            {
                return (int)player.playerClientId;
            }
            catch
            {
                return player.GetInstanceID();
            }
        }

        private static void UpdatePlayerMainEntranceAnchors()
        {
            if (StartOfRound.Instance == null || StartOfRound.Instance.allPlayerScripts == null)
            {
                return;
            }

            PlayerControllerB[] players = StartOfRound.Instance.allPlayerScripts;
            for (int i = 0; i < players.Length; i++)
            {
                PlayerControllerB player = players[i];
                if (player == null)
                {
                    continue;
                }

                int key = GetPlayerKey(player);
                if (key < 0)
                {
                    continue;
                }

                bool isInside = IsPlayerInsideFactory(player);
                bool wasInside = false;
                previousInsideFactoryByPlayer.TryGetValue(key, out wasInside);

                if (!isInside)
                {
                    previousOutsidePositionByPlayer[key] = player.transform.position;
                }
                else if (!wasInside)
                {
                    Vector3 outsidePosition;
                    bool hadOutsidePosition = previousOutsidePositionByPlayer.TryGetValue(key, out outsidePosition);

                    if (!hadOutsidePosition || WasLastOutsidePositionNearMainEntrance(outsidePosition))
                    {
                        mainEntranceInsideAnchorByPlayer[key] = player.transform.position;
                    }
                }

                previousInsideFactoryByPlayer[key] = isInside;
            }
        }

        private static bool WasLastOutsidePositionNearMainEntrance(Vector3 outsidePosition)
        {
            CacheEntrancesIfNeeded();

            float bestAnyDistance = float.MaxValue;
            int bestAnyEntranceId = -1;
            float bestMainDistance = float.MaxValue;

            for (int i = 0; i < cachedEntrances.Count; i++)
            {
                EntranceTeleport entrance = cachedEntrances[i];
                if (entrance == null || !entrance.gameObject.activeInHierarchy)
                {
                    continue;
                }

                bool isEntranceToBuilding = GetBoolMember(entrance, "isEntranceToBuilding", true);
                if (!isEntranceToBuilding)
                {
                    continue;
                }

                int entranceId = GetIntMember(entrance, "entranceId", 0);
                float distance = Vector3.Distance(outsidePosition, entrance.transform.position);

                if (distance < bestAnyDistance)
                {
                    bestAnyDistance = distance;
                    bestAnyEntranceId = entranceId;
                }

                if (entranceId == 0 && distance < bestMainDistance)
                {
                    bestMainDistance = distance;
                }
            }

            if (bestMainDistance <= 25f)
            {
                return true;
            }

            if (bestAnyEntranceId == 0 && bestAnyDistance <= 45f)
            {
                return true;
            }

            return false;
        }

        private static bool TryGetMainEntranceInsideAnchor(PlayerControllerB player, out Vector3 anchor)
        {
            anchor = Vector3.zero;
            int key = GetPlayerKey(player);
            if (key < 0)
            {
                return false;
            }

            return mainEntranceInsideAnchorByPlayer.TryGetValue(key, out anchor);
        }

        private static float GetPathLength(Vector3[] corners)
        {
            if (corners == null || corners.Length < 2)
            {
                return 0f;
            }

            float length = 0f;
            for (int i = 1; i < corners.Length; i++)
            {
                length += Vector3.Distance(corners[i - 1], corners[i]);
            }

            return length;
        }

        private static string GetTransformPath(Transform transform)
        {
            if (transform == null)
            {
                return "";
            }

            string path = transform.name ?? "";
            Transform parent = transform.parent;

            while (parent != null)
            {
                path = (parent.name ?? "") + "/" + path;
                parent = parent.parent;
            }

            return path;
        }

        private static bool IsNearFireExit(Vector3 position, bool wantedEntranceSide, float radius)
        {
            float radiusSquared = radius * radius;

            for (int i = 0; i < cachedEntrances.Count; i++)
            {
                EntranceTeleport entrance = cachedEntrances[i];
                if (entrance == null || !entrance.gameObject.activeInHierarchy)
                {
                    continue;
                }

                int entranceId = GetIntMember(entrance, "entranceId", 0);
                if (entranceId == 0)
                {
                    continue;
                }

                bool isEntranceToBuilding = GetBoolMember(entrance, "isEntranceToBuilding", true);
                if (isEntranceToBuilding != wantedEntranceSide)
                {
                    continue;
                }

                if ((entrance.transform.position - position).sqrMagnitude <= radiusSquared)
                {
                    return true;
                }
            }

            return false;
        }

        private static object GetObjectMember(object target, string memberName)
        {
            if (target == null)
            {
                return null;
            }

            try
            {
                FieldInfo field = AccessTools.Field(target.GetType(), memberName);
                if (field != null)
                {
                    return field.GetValue(target);
                }

                PropertyInfo property = AccessTools.Property(target.GetType(), memberName);
                if (property != null)
                {
                    return property.GetValue(target, null);
                }
            }
            catch
            {
            }

            return null;
        }

        private static string GetActiveDungeonFlowName()
        {
            try
            {
                if (RoundManager.Instance == null)
                {
                    return "";
                }

                object dungeonGenerator = GetObjectMember(RoundManager.Instance, "dungeonGenerator");
                object generator = GetObjectMember(dungeonGenerator, "Generator");
                object dungeonFlow = GetObjectMember(generator, "DungeonFlow");

                UnityEngine.Object flowObject = dungeonFlow as UnityEngine.Object;
                if (flowObject != null && flowObject.name != null)
                {
                    return flowObject.name.ToLower();
                }

                if (dungeonFlow != null)
                {
                    return dungeonFlow.ToString().ToLower();
                }
            }
            catch
            {
            }

            return "";
        }

        private static bool IsMineshaftInteriorActive()
        {
            string flowName = GetActiveDungeonFlowName();

            if (string.IsNullOrEmpty(flowName))
            {
                return false;
            }

            return flowName.Contains("level3") || flowName.Contains("mine") || flowName.Contains("shaft");
        }

        private static void DrawEntranceMarkers(PlayerControllerB targetPlayer, Vector3 playerPosition, Vector2 playerOverlayPosition, bool isInsideFactory)
        {
            bool wantedEntranceSide = !isInsideFactory;
            bool drewMainEntrance = false;

            for (int i = 0; i < cachedEntrances.Count; i++)
            {
                EntranceTeleport entrance = cachedEntrances[i];
                if (entrance == null || !entrance.gameObject.activeInHierarchy)
                {
                    continue;
                }

                bool isEntranceToBuilding = GetBoolMember(entrance, "isEntranceToBuilding", true);
                if (isEntranceToBuilding != wantedEntranceSide)
                {
                    continue;
                }

                int entranceId = GetIntMember(entrance, "entranceId", 0);
                int objectId = entrance.GetInstanceID();

                Vector3 targetPos = entrance.transform.position;

                if (entranceId == 0)
                {
                    if (drewMainEntrance)
                    {
                        continue;
                    }

                    if (isInsideFactory)
                    {
                        bool useElevatorPriority = IsMineshaftInteriorActive();

                        if (useElevatorPriority)
                        {
                            Transform elevator = GetElevatorButton();
                            if (elevator != null)
                            {
                                targetPos = elevator.position;
                                objectId = elevator.GetInstanceID();
                            }
                            else
                            {
                                Vector3 rememberedMainExit;
                                if (TryGetMainEntranceInsideAnchor(targetPlayer, out rememberedMainExit))
                                {
                                    targetPos = rememberedMainExit;
                                    objectId = -100000 - GetPlayerKey(targetPlayer);
                                }
                            }
                        }
                        else
                        {
                            Vector3 rememberedMainExit;
                            if (TryGetMainEntranceInsideAnchor(targetPlayer, out rememberedMainExit))
                            {
                                targetPos = rememberedMainExit;
                                objectId = -100000 - GetPlayerKey(targetPlayer);
                            }
                            else
                            {
                                Vector3 nearbyMainExit;
                                int nearbyMainExitObjectId;
                                if (TryGetNearbyInsideMainExitTarget(playerPosition, out nearbyMainExit, out nearbyMainExitObjectId))
                                {
                                    targetPos = nearbyMainExit;
                                    objectId = nearbyMainExitObjectId;
                                }
                                else
                                {
                                    Transform elevator = GetElevatorButton();
                                    if (elevator != null)
                                    {
                                        targetPos = elevator.position;
                                        objectId = elevator.GetInstanceID();
                                    }
                                }
                            }
                        }
                    }

                    DrawNavMeshRoute(
                        objectId,
                        playerPosition,
                        targetPos,
                        new Color(1f, 0.55f, 0.1f, 0.70f),
                        new Color(1f, 0.55f, 0.1f, 1f),
                        "M"
                    );

                    drewMainEntrance = true;
                }
                else
                {
                    DrawNavMeshRoute(
                        objectId,
                        playerPosition,
                        targetPos,
                        new Color(0.75f, 0.25f, 1f, 0.55f),
                        new Color(0.75f, 0.25f, 1f, 1f),
                        "F"
                    );
                }
            }
        }

        private static Vector2 GetRouteTargetPosition(Vector3 targetWorldPosition)
        {
            Camera camera = GetCurrentMapCamera();
            if (camera == null || routeOverlayRect == null)
            {
                return Vector2.zero;
            }

            Vector3 viewportPosition = camera.WorldToViewportPoint(targetWorldPosition);

            float width = routeOverlayRect.rect.width;
            float height = routeOverlayRect.rect.height;

            if (width <= 1f || height <= 1f)
            {
                width = Mathf.Max(100f, Plugin.MapSize.Value - 60f);
                height = width;
            }

            return new Vector2((viewportPosition.x - 0.5f) * width, (viewportPosition.y - 0.5f) * height);
        }

        private static Vector2 ClampToRouteOverlay(Vector2 position)
        {
            float halfX = routeOverlayRect.rect.width / 2f - 7f;
            float halfY = routeOverlayRect.rect.height / 2f - 7f;

            if (halfX <= 0)
            {
                halfX = 100f;
            }

            if (halfY <= 0)
            {
                halfY = 100f;
            }

            return new Vector2(
                Mathf.Clamp(position.x, -halfX, halfX),
                Mathf.Clamp(position.y, -halfY, halfY)
            );
        }

        private static void CacheEntrancesIfNeeded()
        {
            if (Time.time < nextEntranceCacheTime && cachedEntrances.Count > 0)
            {
                return;
            }

            nextEntranceCacheTime = Time.time + 5f;
            cachedEntrances.Clear();

            EntranceTeleport[] entrances = UnityEngine.Object.FindObjectsOfType<EntranceTeleport>();
            if (entrances == null)
            {
                return;
            }

            for (int i = 0; i < entrances.Length; i++)
            {
                if (entrances[i] != null)
                {
                    cachedEntrances.Add(entrances[i]);
                }
            }
        }

        private static void AddRouteMarker(Vector2 anchoredPosition, Color color, float size, string label)
        {
            GameObject marker = GetRouteMarkerFromPool();
            marker.SetActive(true);

            RectTransform rect = marker.GetComponent<RectTransform>();
            rect.anchoredPosition = anchoredPosition;
            rect.sizeDelta = new Vector2(size, size);

            Image image = marker.GetComponent<Image>();
            image.color = color;

            Text textComponent = marker.GetComponentInChildren<Text>();
            if (textComponent != null)
            {
                textComponent.text = label;
                textComponent.gameObject.SetActive(!string.IsNullOrEmpty(label));
            }
        }

        private static void AddRouteLine(Vector2 start, Vector2 end, Color color, float thickness)
        {
            Vector2 direction = end - start;
            float length = direction.magnitude;

            if (length < 1f)
            {
                return;
            }

            GameObject line = GetRouteLineFromPool();
            line.SetActive(true);

            RectTransform rect = line.GetComponent<RectTransform>();
            rect.anchoredPosition = start;
            rect.sizeDelta = new Vector2(length, thickness);
            rect.localEulerAngles = new Vector3(0f, 0f, Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg);

            Image image = line.GetComponent<Image>();
            image.color = color;
        }

        private static GameObject GetRouteMarkerFromPool()
        {
            for (int i = 0; i < routeMarkers.Count; i++)
            {
                if (!routeMarkers[i].activeSelf)
                {
                    return routeMarkers[i];
                }
            }

            GameObject marker = new GameObject("RouteMarker");
            marker.transform.SetParent(routeOverlayObject.transform, false);

            Image image = marker.AddComponent<Image>();
            image.sprite = whiteSprite;
            image.color = Color.white;

            RectTransform rect = marker.GetComponent<RectTransform>();
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = new Vector2(14f, 14f);

            GameObject textObj = new GameObject("MarkerText");
            textObj.transform.SetParent(marker.transform, false);

            Text text = textObj.AddComponent<Text>();
            text.font = uiFont;
            text.fontSize = 11;
            text.alignment = TextAnchor.MiddleCenter;
            text.color = Color.black;

            RectTransform textRect = textObj.GetComponent<RectTransform>();
            textRect.anchorMin = Vector2.zero;
            textRect.anchorMax = Vector2.one;
            textRect.offsetMin = Vector2.zero;
            textRect.offsetMax = Vector2.zero;

            routeMarkers.Add(marker);
            return marker;
        }

        private static GameObject GetRouteLineFromPool()
        {
            for (int i = 0; i < routeLines.Count; i++)
            {
                if (!routeLines[i].activeSelf)
                {
                    return routeLines[i];
                }
            }

            GameObject line = new GameObject("RouteLine");
            line.transform.SetParent(routeOverlayObject.transform, false);

            Image image = line.AddComponent<Image>();
            image.sprite = whiteSprite;
            image.color = Color.white;

            RectTransform rect = line.GetComponent<RectTransform>();
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0f, 0.5f);
            rect.sizeDelta = new Vector2(10f, 2f);

            routeLines.Add(line);
            return line;
        }

        private static void HideRouteObjects()
        {
            for (int i = 0; i < routeMarkers.Count; i++)
            {
                routeMarkers[i].SetActive(false);
            }

            for (int i = 0; i < routeLines.Count; i++)
            {
                routeLines[i].SetActive(false);
            }
        }

        private static Texture GetShipMapTexture()
        {
            if (StartOfRound.Instance == null || StartOfRound.Instance.mapScreen == null)
            {
                return null;
            }

            ManualCameraRenderer mapScreen = StartOfRound.Instance.mapScreen;
            mapScreen.enabled = true;

            Camera privateMapCamera = GetPrivateMapCamera(mapScreen);
            Camera publicCamera = mapScreen.cam;

            Texture publicTexture = GetTextureFromCamera(publicCamera);
            if (publicTexture != null)
            {
                return publicTexture;
            }

            Texture privateTexture = GetTextureFromCamera(privateMapCamera);
            if (privateTexture != null)
            {
                return privateTexture;
            }

            return null;
        }

        internal static void KeepMapCameraAlive(ManualCameraRenderer renderer)
        {
            if (renderer == null || !Plugin.ShowMap.Value)
            {
                return;
            }

            renderer.enabled = true;

            Camera publicCamera = renderer.cam;
            Camera privateMapCamera = GetPrivateMapCamera(renderer);

            if (publicCamera != null)
            {
                if (!publicCamera.gameObject.activeInHierarchy)
                {
                    publicCamera.gameObject.SetActive(true);
                }

                publicCamera.enabled = true;
            }

            if (privateMapCamera != null)
            {
                if (!privateMapCamera.gameObject.activeInHierarchy)
                {
                    privateMapCamera.gameObject.SetActive(true);
                }

                privateMapCamera.enabled = true;
            }

            if (privateMapCamera != null &&
                privateMapCamera.targetTexture == null &&
                publicCamera != null &&
                publicCamera.targetTexture != null)
            {
                privateMapCamera.targetTexture = publicCamera.targetTexture;
            }

            if (publicCamera != null &&
                publicCamera.targetTexture == null &&
                privateMapCamera != null &&
                privateMapCamera.targetTexture != null)
            {
                publicCamera.targetTexture = privateMapCamera.targetTexture;
            }

            KeepContourMapAlive(renderer);
        }

        private static void KeepContourMapAlive(ManualCameraRenderer renderer)
        {
            if (renderer == null || StartOfRound.Instance == null)
            {
                return;
            }

            GameObject contourMap = GetContourMap(renderer);
            if (contourMap == null)
            {
                return;
            }

            if (StartOfRound.Instance.inShipPhase)
            {
                if (contourMap.activeSelf)
                {
                    contourMap.SetActive(false);
                }

                return;
            }

            Transform targetTransform = null;
            bool targetInsideFactory = false;

            if (renderer.targetedPlayer != null)
            {
                targetTransform = renderer.targetedPlayer.transform;
                targetInsideFactory = IsPlayerInsideFactory(renderer.targetedPlayer);
            }
            else
            {
                int targetIndex = GetTargetTransformIndex(renderer, -1);
                IList radarTargets = renderer.radarTargets as IList;
                if (radarTargets != null && targetIndex >= 0 && targetIndex < radarTargets.Count)
                {
                    targetTransform = GetRadarTargetTransform(radarTargets[targetIndex]);
                }
            }

            bool shouldShowContour = targetTransform != null &&
                !targetInsideFactory &&
                targetTransform.position.y > -80f;

            if (!shouldShowContour)
            {
                if (contourMap.activeSelf)
                {
                    contourMap.SetActive(false);
                }

                return;
            }

            if (!contourMap.activeSelf)
            {
                contourMap.SetActive(true);
            }

            Vector3 contourPosition = contourMap.transform.position;
            contourMap.transform.position = new Vector3(
                contourPosition.x,
                targetTransform.position.y - 1.5f,
                contourPosition.z
            );
        }

        private static GameObject GetContourMap(ManualCameraRenderer renderer)
        {
            GameObject contourMap = null;

            try
            {
                if (contourMapField != null)
                {
                    contourMap = contourMapField.GetValue(renderer) as GameObject;
                }
            }
            catch
            {
            }

            if (contourMap != null)
            {
                return contourMap;
            }

            try
            {
                contourMap = GameObject.FindGameObjectWithTag("TerrainContourMap");
            }
            catch
            {
                contourMap = null;
            }

            if (contourMap != null && contourMapField != null)
            {
                try
                {
                    contourMapField.SetValue(renderer, contourMap);
                }
                catch
                {
                }
            }

            return contourMap;
        }

        internal static Camera GetPrivateMapCamera(ManualCameraRenderer renderer)
        {
            if (renderer == null)
            {
                return null;
            }

            try
            {
                if (mapCameraField1 != null)
                {
                    Camera c = mapCameraField1.GetValue(renderer) as Camera;
                    if (c != null)
                    {
                        return c;
                    }
                }

                if (mapCameraField2 != null)
                {
                    Camera c = mapCameraField2.GetValue(renderer) as Camera;
                    if (c != null)
                    {
                        return c;
                    }
                }

                if (mapCameraField3 != null)
                {
                    Camera c = mapCameraField3.GetValue(renderer) as Camera;
                    if (c != null)
                    {
                        return c;
                    }
                }
            }
            catch
            {
            }

            return null;
        }

        private static Camera GetCurrentMapCamera()
        {
            if (StartOfRound.Instance == null || StartOfRound.Instance.mapScreen == null)
            {
                return null;
            }

            ManualCameraRenderer renderer = StartOfRound.Instance.mapScreen;
            return renderer.cam ?? GetPrivateMapCamera(renderer);
        }

        private static Texture GetTextureFromCamera(Camera camera)
        {
            if (camera == null)
            {
                return null;
            }

            camera.enabled = true;
            RenderTexture renderTexture = camera.targetTexture;
            if (renderTexture == null)
            {
                return null;
            }

            try
            {
                if (!renderTexture.IsCreated())
                {
                    renderTexture.Create();
                }
            }
            catch
            {
            }

            return renderTexture;
        }

        private static void TryInvokeMapTargetUpdate()
        {
            if (StartOfRound.Instance == null || StartOfRound.Instance.mapScreen == null)
            {
                return;
            }

            try
            {
                if (updateMapTargetMethod != null)
                {
                    updateMapTargetMethod.Invoke(StartOfRound.Instance.mapScreen, null);
                }
            }
            catch
            {
            }
        }


        private static int GetTargetTransformIndex(ManualCameraRenderer renderer, int fallback)
        {
            if (renderer == null || targetTransformIndexField == null)
            {
                return fallback;
            }

            try
            {
                object value = targetTransformIndexField.GetValue(renderer);
                if (value is int)
                {
                    return (int)value;
                }
            }
            catch
            {
            }

            return fallback;
        }

        private static void SetTargetTransformIndex(ManualCameraRenderer renderer, int value)
        {
            if (renderer == null || targetTransformIndexField == null || value < 0)
            {
                return;
            }

            try
            {
                targetTransformIndexField.SetValue(renderer, value);
            }
            catch
            {
            }
        }

        private static PlayerControllerB GetLocalPlayer()
        {
            if (GameNetworkManager.Instance != null && GameNetworkManager.Instance.localPlayerController != null)
            {
                return GameNetworkManager.Instance.localPlayerController;
            }

            if (StartOfRound.Instance != null && StartOfRound.Instance.localPlayerController != null)
            {
                return StartOfRound.Instance.localPlayerController;
            }

            return null;
        }

        private static bool IsPlayerInShip(PlayerControllerB player)
        {
            if (player == null)
            {
                return false;
            }

            return GetBoolMember(player, "isInHangarShipRoom", false);
        }

        private static bool IsPlayerInsideFactory(PlayerControllerB player)
        {
            if (player == null)
            {
                return false;
            }

            return GetBoolMember(player, "isInsideFactory", false);
        }

        private static bool GetBoolMember(object target, string memberName, bool fallback)
        {
            if (target == null)
            {
                return fallback;
            }

            try
            {
                FieldInfo field = AccessTools.Field(target.GetType(), memberName);
                if (field != null)
                {
                    object fieldValue = field.GetValue(target);
                    if (fieldValue is bool)
                    {
                        return (bool)fieldValue;
                    }
                }

                PropertyInfo property = AccessTools.Property(target.GetType(), memberName);
                if (property != null)
                {
                    object propertyValue = property.GetValue(target, null);
                    if (propertyValue is bool)
                    {
                        return (bool)propertyValue;
                    }
                }

                return fallback;
            }
            catch
            {
                return fallback;
            }
        }

        private static int GetIntMember(object target, string memberName, int fallback)
        {
            if (target == null)
            {
                return fallback;
            }

            try
            {
                FieldInfo field = AccessTools.Field(target.GetType(), memberName);
                if (field != null)
                {
                    object fieldValue = field.GetValue(target);
                    if (fieldValue is int)
                    {
                        return (int)fieldValue;
                    }
                }

                PropertyInfo property = AccessTools.Property(target.GetType(), memberName);
                if (property != null)
                {
                    object propertyValue = property.GetValue(target, null);
                    if (propertyValue is int)
                    {
                        return (int)propertyValue;
                    }
                }

                return fallback;
            }
            catch
            {
                return fallback;
            }
        }

        private static Text CreateText(string name, Transform parent, string text, int fontSize, TextAnchor alignment)
        {
            GameObject textObject = new GameObject(name);
            textObject.transform.SetParent(parent, false);

            Text uiText = textObject.AddComponent<Text>();
            uiText.font = uiFont;
            uiText.text = text;
            uiText.fontSize = fontSize;
            uiText.color = Color.white;
            uiText.alignment = alignment;
            uiText.horizontalOverflow = HorizontalWrapMode.Wrap;
            uiText.verticalOverflow = VerticalWrapMode.Overflow;

            return uiText;
        }

        private static Sprite CreateSprite(Color color)
        {
            Texture2D texture = new Texture2D(1, 1);
            texture.SetPixel(0, 0, color);
            texture.Apply();

            return Sprite.Create(
                texture,
                new Rect(0f, 0f, 1f, 1f),
                new Vector2(0.5f, 0.5f)
            );
        }

        private static string OnOff(bool value)
        {
            return value ? "ON" : "OFF";
        }

        internal static void Destroy()
        {
            if (canvasObject != null)
            {
                UnityEngine.Object.Destroy(canvasObject);
                canvasObject = null;
            }

            routeMarkers.Clear();
            routeLines.Clear();
            cachedEntrances.Clear();

            navPaths.Clear();
            navPathTimers.Clear();
            previousInsideFactoryByPlayer.Clear();
            previousOutsidePositionByPlayer.Clear();
            mainEntranceInsideAnchorByPlayer.Clear();

            suppressTargetPatch = false;
            personalTargetApplied = false;
            realTerminalTargetIndex = -1;

            created = false;
            lastInputFrame = -1;
            nextEntranceCacheTime = 0f;
            nextElevatorCacheTime = 0f;
        }
    }
}
