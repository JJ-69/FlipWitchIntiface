using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;
using Buttplug.Client;
using System;
using System.Threading.Tasks;
using System.Reflection;

[BepInPlugin("com.example.flipwitch.buttplug", "FlipWitch Buttplug Mod", "1.0.0")]
public class HealthLogger : BaseUnityPlugin
{
    private static Harmony harmonyInstance;

    public void Awake()
    {
        Logger.LogInfo("HealthLogger Awake called!");
        SceneManager.sceneLoaded += OnSceneLoaded;
        
        // Apply Harmony patches
        harmonyInstance = new Harmony("com.example.flipwitch.buttplug");
        harmonyInstance.PatchAll();
        Logger.LogInfo("Harmony patches applied");
    }

    private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        Logger.LogInfo(string.Format("Scene loaded: {0}", scene.name));
        
        // Create a GameObject to hold our MonoBehaviour
        if (GameObject.Find("ButtplugBehaviour") == null)
        {
            Logger.LogInfo("Creating ButtplugBehaviour GameObject...");
            var obj = new GameObject("ButtplugBehaviour");
            obj.AddComponent<ButtplugBehaviour>();
            DontDestroyOnLoad(obj);
            Logger.LogInfo("ButtplugBehaviour created!");
        }
    }
}

public class ButtplugBehaviour : MonoBehaviour
{
    public static ButtplugBehaviour instance;
    
    private int lastHealth = -1;
    private bool isConnected = false;
    private ButtplugClient client;
    private const float CheckInterval = 0.1f;
    private float lastCheckTime = 0f;
    
    private bool isGameOver = false;
    private System.Collections.IEnumerator gameOverVibrateCoroutine;
    
    // Config values
    private float vibrationIntensityLow;
    private float vibrationIntensityMedium;
    private float vibrationIntensityHigh;
    private float vibrationIntensityGameOver;
    private string buttplugWebsocketAddress;
    private bool enableDamageDealt;
    private bool enableDamageReceived;
    private bool enableJumping;
    private bool enableRolling;
    private bool enableGameOver;

    private void Start()
    {
        instance = this;
        LoadConfig();
        ConnectToButtplug();
    }

    private void LoadConfig()
    {
        ConfigFile configFile = new ConfigFile(BepInEx.Paths.ConfigPath + "/FlipWitchIntiface.cfg", true);
        
        vibrationIntensityLow = configFile.Bind(
            "Intensity",
            "LowIntensity",
            0.3f,
            "Vibration intensity for low impacts (0.0-1.0)"
        ).Value;
        
        vibrationIntensityMedium = configFile.Bind(
            "Intensity",
            "MediumIntensity",
            0.6f,
            "Vibration intensity for medium impacts (0.0-1.0)"
        ).Value;
        
        vibrationIntensityHigh = configFile.Bind(
            "Intensity",
            "HighIntensity",
            1.0f,
            "Vibration intensity for high impacts (0.0-1.0)"
        ).Value;
        
        vibrationIntensityGameOver = configFile.Bind(
            "Intensity",
            "GameOverIntensity",
            1.0f,
            "Vibration intensity during game over (0.0-1.0)"
        ).Value;
        
        buttplugWebsocketAddress = configFile.Bind(
            "Connection",
            "WebsocketAddress",
            "ws://127.0.0.1:12345",
            "Buttplug server websocket address"
        ).Value;
        
        enableDamageDealt = configFile.Bind(
            "Features",
            "EnableDamageDealt",
            true,
            "Enable vibration when player deals damage"
        ).Value;
        
        enableDamageReceived = configFile.Bind(
            "Features",
            "EnableDamageReceived",
            true,
            "Enable vibration when player takes damage"
        ).Value;
        
        enableJumping = configFile.Bind(
            "Features",
            "EnableJumping",
            true,
            "Enable vibration when player jumps"
        ).Value;
        
        enableRolling = configFile.Bind(
            "Features",
            "EnableRolling",
            true,
            "Enable vibration when player rolls"
        ).Value;
        
        enableGameOver = configFile.Bind(
            "Features",
            "EnableGameOver",
            true,
            "Enable vibration during game over"
        ).Value;
        
        Debug.Log("[Buttplug] Config loaded");
    }

    private async void ConnectToButtplug()
    {
        try
        {
            client = new ButtplugClient("FlipWitch Mod");
            
            client.DeviceAdded += (_, args) =>
            {
                Debug.Log(string.Format("[Buttplug] Device connected: {0}", args.Device.Name));
            };
            
            client.DeviceRemoved += (_, args) =>
            {
                Debug.Log(string.Format("[Buttplug] Device disconnected: {0}", args.Device.Name));
            };
            
            client.ErrorReceived += (_, args) =>
            {
                Debug.Log(string.Format("[Buttplug] Server error: {0}", args.Exception.Message));
            };

            var connector = new ButtplugWebsocketConnector(new Uri(buttplugWebsocketAddress));
            await client.ConnectAsync(connector);
            isConnected = true;
            
            await client.StartScanningAsync();
            await Task.Delay(2000);
            await client.StopScanningAsync();
            
            int deviceCount = client.Devices.Length;
            Debug.Log(string.Format("[Buttplug] Connected with {0} device(s)", deviceCount));
        }
        catch (Exception ex)
        {
            Debug.Log(string.Format("[Buttplug] Connection failed: {0}", ex.Message));
            isConnected = false;
        }
    }

    private void Update()
    {
        if (!isConnected || SwitchDatabase.instance == null)
            return;

        // Detect game over state changes - check if GameOverManager is active
        bool gameOverManagerExists = SwitchDatabase.instance.gameOverManager != null;
        bool currentGameOverState = gameOverManagerExists && SwitchDatabase.instance.gameOverManager.gameObject.activeSelf;
        
        if (currentGameOverState && !isGameOver)
        {
            // Game over started
            Debug.Log("[Buttplug] Game Over detected - starting vibration loop");
            isGameOver = true;
            gameOverVibrateCoroutine = GameOverVibrateLoop();
            StartCoroutine(gameOverVibrateCoroutine);
        }
        else if (!currentGameOverState && isGameOver)
        {
            // Game over ended
            Debug.Log("[Buttplug] Game Over ended - stopping vibration loop");
            isGameOver = false;
            if (gameOverVibrateCoroutine != null)
            {
                StopCoroutine(gameOverVibrateCoroutine);
                gameOverVibrateCoroutine = null;
            }
        }

        // Only check damage if not in game over
        if (isGameOver)
            return;

        // Throttle checks
        if (Time.time - lastCheckTime < CheckInterval)
            return;

        lastCheckTime = Time.time;

        int currentHealth = SwitchDatabase.instance.getPlayerHealth();
        int maxHealth = SwitchDatabase.instance.getPlayerHealthCap();

        // Check if we took damage
        if (currentHealth < lastHealth && lastHealth > 0 && enableDamageReceived)
        {
            int damageAmount = lastHealth - currentHealth;
            double intensity = Math.Min(1.0, damageAmount / 40.0);
            int duration = damageAmount * 10 * 2;
            
            // Use config-based intensity if damage is low/medium/high
            if (damageAmount <= 10)
                intensity = vibrationIntensityLow;
            else if (damageAmount <= 20)
                intensity = vibrationIntensityMedium;
            else
                intensity = vibrationIntensityHigh;
            
            VibrateAllDevices(intensity, duration);
        }
        
        lastHealth = currentHealth;
    }

    private async void VibrateAllDevices(double intensity, int duration)
    {
        if (client == null || client.Devices.Length == 0)
            return;

        try
        {
            foreach (var device in client.Devices)
            {
                try
                {
                    // Start vibration
                    await device.VibrateAsync(intensity);
                    // Wait for duration then stop
                    await Task.Delay(duration);
                    await device.VibrateAsync(0);
                }
                catch (Exception ex)
                {
                    Debug.Log(string.Format("[Buttplug] Device {0} error: {1}", device.Name, ex.Message));
                }
            }
        }
        catch (Exception ex)
        {
            Debug.Log(string.Format("[Buttplug] Failed to send vibrate command: {0}", ex.Message));
        }
    }

    private System.Collections.IEnumerator GameOverVibrateLoop()
    {
        // Send periodic vibrations every 1.5 seconds during game over
        while (isGameOver && enableGameOver)
        {
            VibrateAllDevices(vibrationIntensityGameOver, 300);
            yield return new WaitForSecondsRealtime(1.0f);
        }
    }

    public void OnPlayerAttack(PlayerAttackTypes attackType, float damageAmount)
    {
        if (!isConnected || client == null || client.Devices.Length == 0 || !enableDamageDealt)
            return;
        
        // Different vibrations for different attack types
        switch (attackType)
        {
            case PlayerAttackTypes.MeleeWeak:
                // Weak melee: short, light pulse
                VibrateAllDevices(vibrationIntensityLow, 80);
                break;
            case PlayerAttackTypes.MeleeStrong:
                // Strong melee: longer, stronger pulse
                VibrateAllDevices(vibrationIntensityHigh, 150);
                break;
            case PlayerAttackTypes.Ranged:
                // Ranged: quick pulse
                VibrateAllDevices(vibrationIntensityMedium, 80);
                break;
        }
    }

    public void OnPlayerJump(bool isDoubleJump)
    {
        if (!isConnected || client == null || client.Devices.Length == 0 || !enableJumping)
            return;
        
        if (isDoubleJump)
        {
            Debug.Log("[Buttplug] Double jump detected");
            VibrateAllDevices(vibrationIntensityMedium, 200);
        }
        else
        {
            Debug.Log("[Buttplug] Single jump detected");
            VibrateAllDevices(vibrationIntensityLow, 120);
        }
    }

    public void OnPlayerRoll(bool isLongRoll)
    {
        if (!isConnected || client == null || client.Devices.Length == 0 || !enableRolling)
            return;
        
        if (isLongRoll)
        {
            Debug.Log("[Buttplug] Long roll detected");
            VibrateAllDevices(vibrationIntensityMedium, 200);
        }
        else
        {
            Debug.Log("[Buttplug] Short roll detected");
            VibrateAllDevices(vibrationIntensityLow, 150);
        }
    }

    private void OnDestroy()
    {
        client = null;
        instance = null;
    }
}

[HarmonyPatch(typeof(DamageValueManager), "calculatePlayerDamageAmount")]
public class DamageValueManagerPatch
{
    public static void Postfix(PlayerAttackTypes attackType, float __result)
    {
        if (ButtplugBehaviour.instance != null)
        {
            ButtplugBehaviour.instance.OnPlayerAttack(attackType, __result);
        }
    }
}

[HarmonyPatch(typeof(PlayerController), "applyJumpTick")]
public class PlayerApplyJumpTickPatch
{
    public static void Postfix(PlayerController __instance)
    {
        // Use reflection to access private fields
        var singleJumpField = typeof(PlayerController).GetField("singleJump", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        var doubleJumpField = typeof(PlayerController).GetField("doubleJump", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        
        bool singleJump = (bool)singleJumpField.GetValue(__instance);
        bool doubleJump = (bool)doubleJumpField.GetValue(__instance);
        
        if (ButtplugBehaviour.instance != null)
        {
            if (doubleJump)
            {
                ButtplugBehaviour.instance.OnPlayerJump(isDoubleJump: true);
            }
            else if (singleJump)
            {
                ButtplugBehaviour.instance.OnPlayerJump(isDoubleJump: false);
            }
        }
    }
}

[HarmonyPatch(typeof(PlayerMovement), "_StartRoll")]
public class PlayerStartRollPatch
{
    public static void Postfix(bool longRoll)
    {
        if (ButtplugBehaviour.instance != null)
        {
            ButtplugBehaviour.instance.OnPlayerRoll(longRoll);
        }
    }
}
