# 04 - Built-in Mod Loader, Harmony, Build Target, MP Compatibility

Status tags: **[O]** = observed directly in decompiled code, shipped files, or the user's machine. **[I]** = inferred, not verified at runtime.

Sources: `BattleTech.ModSupport.ModLoader`, `BaseModDef`, `GameModDef`, `BattleTech.ModSupport.Utils.AssemblyUtil`, `...Utils.LoadOrder`, `...ModLogger`, `BattleTech.UI.ModManagerScreen`, `BattleTech.UI.MainMenu`, `BattleTech.UnityGameInstance`, `BattleTech.Data.DataManager`, `BattleTech.Network.Server.NetworkServerAuthentication`, `...Client.AbstractSocketConnectionStrategy`, `BattleTech.MultiplayerGameVerification`. All are in Assembly-CSharp.dll.

---

## 1. The built-in mod loader

### 1.1 How it is enabled

- **[O]** There is no command-line flag. The loader doesn't read `-mods` or any other launch argument.
- **[O]** The only switch is the Unity PlayerPrefs integer `ModsEnabled`, read once and cached by `ModLoader.AreModsEnabled`. The default is 0, so mods are off.
- **[O]** The setting is changed in game: Main Menu, then the **"Mods"** button, which opens `ModManagerScreen`. Turn on the "mods enabled" toggle and press Save. A popup says "Changes to mods require a restart of the client!". On confirm, the game writes the PlayerPrefs value and the per-mod status file.
- **[O]** A restart is required, because the value is cached and loading only runs at startup.
- **[O]** On the user's machine the registry key `HKCU\Software\Harebrained Schemes\BattleTech` has no `ModsEnabled*` value yet, so mods are currently disabled. Unity stores PlayerPrefs in the registry under a hashed name such as `ModsEnabled_h<hash>`, which is why the toggle is the practical way to turn it on.
- **[O]** The same screen also lets the user turn individual mods on and off. That per-mod state lives in `mods/HBS/Cache/mod_status.json`, with entries of name, enabled and failedToLoad.
- **[O]** A new mod that is not in the status file yet is loaded if its own `Enabled` is true.

### 1.2 Where Mods/ lives

- **[O]** The root is `Environment.SpecialFolder.MyDocuments` + `My Games`, then `BattleTech/mods`.
- **[O]** On this machine, MyDocuments is redirected by OneDrive, so the folder is `C:\Users\whytw\OneDrive\Documents\My Games\BattleTech\mods\`. It already exists and holds `HBS\`, which contains `0Harmony.dll`, `Cache\`, `Database\` and the README PDF, plus an empty `modloader.log`.
- **[O]** The root can be redirected. If `Application.persistentDataPath/modFolderRedirect.txt` exists, its trimmed contents must be an absolute directory that exists.
  - When the redirect works, `mods` is placed directly under that directory, with no extra `BattleTech` level.
  - When the redirect fails, an error is logged and the default path is used.
  - **[I]** persistentDataPath is `%USERPROFILE%\AppData\LocalLow\Harebrained Schemes\BattleTech`. That folder exists on this machine.
- **[O]** How mods are found:
  - The loader searches **recursively** under `mods/` for files named `mod.json`, which become GameMods, and `systemMod.json`, which become SystemMods.
  - The Id of each mod's manifest entry is the name of its parent folder.
  - A mod's `Directory` is the folder that holds its `mod.json`.
- **[O]** The `mods/HBS` folder is created from `BattleTech_Data/StreamingAssets/data/mods/HBS` if it is missing. Mods must not live in `HBS`.
- **[O]** The game install also ships `StreamingAssets/data/mods/GameMods/ModTemplate.json`. It holds the fields Name, Directory, ModVersion, HarmonyVersion, BattletechVersion and Enabled. It is stale: it doesn't match `BaseModDef` (see below), so ignore it.

### 1.3 mod.json schema

A `mod.json` file is deserialized into `GameModDef`, which derives from `BaseModDef`, with Newtonsoft `JsonConvert.PopulateObject` **[O]**. Property names match the C# names; Newtonsoft matching is case-insensitive.

**BaseModDef fields [O]:**

| Field | Type | Default | Meaning |
|---|---|---|---|
| `Name` | string | **required** | The unique key. Dependencies, load order and the status file all use it. |
| `Description`, `Author`, `Website`, `Contact`, `Version` | string | null | Information only. `Version` is printed in the log. |
| `PackagedOn` | DateTime? | null | Information only. |
| `BattleTechVersionMin` / `Max` / `BattleTechVersion` | string | null | Declared, but the loader code reviewed never reads them **[O within ModLoader]**. |
| `Enabled` | bool | true | If false, the mod is skipped. |
| `DependsOn` | string[] | [] | Hard dependencies, by mod Name. The loader resolves them transitively. If a dependency is missing or failed, this mod fails too. |
| `OptionallyDependsOn` | string[] | [] | Soft ordering only: load after these mods if they are present. |
| `ConflictsWith` | string[] | [] | If any mod named here is present, this mod is not loaded. |
| `IgnoreLoadFailure` | bool | false | Only suppresses the warning when this mod fails. |
| `DLL` | string | null | Path to the DLL, relative to the mod folder. If null, no code is loaded. |
| `DLLEntryPoint` | string | null | Either `"Namespace.Type.Method"` or just `"Method"`. When omitted, the method name is `Init`. |
| `EnableAssemblyVersionCheck` | bool | false | If false, the loaded assembly is registered in the loader's AssemblyResolve map by its simple name, so other mods can bind to it at any version. |
| `CustomResourceTypes` | string[] | [] | Custom manifest types. Not needed here. |
| `Settings` | JObject | {} | Passed to the entry point as a compact JSON string. |
| `IsSaveAffecting` | bool (public field) | **true** | If true, the mod is recorded in saves as required (see 1.6). |

**GameModDef extras [O]:**

| Field | Default | Meaning |
|---|---|---|
| `LoadImplicitManifest` | true | Automatically adds `<mod>/StreamingAssets` as a merge manifest. If that folder doesn't exist, it is skipped without a warning. |
| `Manifest` | [] | List of manifest entries. |
| `RemoveManifestEntries` | [] | Manifest entries to remove. |
| `DataAddendumEntries` | [] | Data addendum entries. |
| `SqlEntries` | [] | SQL entries. |
| `RequiredDLCs` | [] | DLCs the mod needs. If the player doesn't own them, a popup appears after content packs load. |

**[I]** Don't put comments in `mod.json`. Mod defs go through the DataManager's GameModDef loader, and it was not checked whether that loader strips HBS-style comments.

### 1.4 How the DLL entry point is found and called [O]

1. The DLL path is the mod's `Directory` combined with `DLL`. If the file is missing, the loader logs an error and the mod fails.
2. The assembly is loaded with `Assembly.LoadFrom`.
3. Finding the method:
   - **If `DLLEntryPoint` contains a type** (`"NS.Type.Init"`), the loader looks up that exact type and takes its public static method of that name.
     - If the type name is wrong, the lookup yields null. That causes a NullReferenceException, which the outer try/catch logs as "Tried to load mod ... something went wrong", and the mod fails **[I from code shape]**.
   - **If no type is given**, the loader scans **every type** in the assembly and takes each one that has a public static method with that name. **Every match is invoked.** So always give the full `Namespace.Type.Method`, or make sure only one public static `Init` exists in the DLL.
4. Binding the arguments. The loader tries name-based binding first, then type-based binding:
   - **By parameter name.** Each parameter's name must be one of these keys, with type `string`:
     - Directory keys: `modDir`, `modDirectory`, `directory`.
     - Settings JSON keys: `modSettings`, `settings`, `settingsJson`, `settingsJSON`, `JSON`, `json`.
     - A method with no parameters also binds.
   - **By position:** exactly `(string, string)`, meaning (directory, settingsJson).
   - Recommended signature: `public static void Init(string modDirectory, string settingsJson)`.
5. If the method throws, the exception is logged and the mod is marked failed. The loader does not roll back any Harmony patches the mod had already applied **[I]**.
6. Optional second callback: after all mods and data have loaded, the loader looks for a public static method named `FinishedLoading` in every type of each loaded mod assembly. It is called with named parameters only: `loadOrder` (List&lt;string&gt;), plus `customResources` if the mod declared custom types. A mismatched signature is logged as an error but is not fatal.
7. Assembly resolution: the loader adds an AppDomain `AssemblyResolve` handler.
   - It maps the simple name `0Harmony` to the Harmony assembly the game already loaded, at any version.
   - It also maps each loaded mod assembly whose `EnableAssemblyVersionCheck` is false.
   - So a mod built against `0Harmony` 1.2.0.1 binds to the game's copy. **Do not ship a 0Harmony.dll** in the mod folder.

### 1.5 Load order and when DLL mods run

**[O]** Startup sequence:

1. `UnityGameInstance.Reset()` runs on the first start, when `Game == null`. It does the following before the main menu:
   1. Creates the GameInstance.
   2. Initializes user settings and saves.
   3. Clears the DataManager.
   4. Calls `ModLoader.Init(OnModsInitComplete)`.
2. `ModLoader.Init`:
   1. Sets up paths and creates `modloader.log` (the previous run's log is kept as `modloader_previous.log`).
   2. Copies the HBS folder if needed.
   3. Reads the Harmony FileVersion, which the Mods screen shows.
   4. Applies its own Harmony patches under the id `"ModLoader"`.
   5. Scans for `mod.json` and `systemMod.json`.
   6. If none are found, it finishes right away. Otherwise it mounts manifest addenda and asks the DataManager to load the mod defs.
3. `PopulateSystemModDefs` is where the gate sits. If `ModsEnabled` is 0, the loader logs "Mod System was disabled", calls the completion callback, and stops. **No DLL is loaded.**
4. If mods are enabled:
   1. SystemMods are loaded.
   2. Game mod defs are loaded.
   3. `LoadMods`:
      1. If the mod set changed, the cache is cleared.
      2. `InitGameModsLoop` merges dependencies and builds the load order. **Each DLL is loaded and its `Init` is called here, in load order.** Init runs before mod JSON merging and before the database update.
      3. The manifest, merge and database steps run.
      4. `FinishLoop` calls the `FinishedLoading` methods, writes `harmony_summary.log`, and saves the load order.
   4. The completion callback runs.
5. `OnModsInitComplete` then:
   1. Loads ApplicationConstants.
   2. **Computes the MP data hash** (`GameDefinitionHash`) for the log.
   3. Runs `Game.LoadDependencies()` and creates CombatGameConstants.
   4. Sets up localization.

   So a mod's `Init` runs before any combat or multiplayer object exists, which makes it safe to patch types like `CombatGameState` and the network classes. Patch only; don't touch game state in `Init`.
6. Load order algorithm **[O]**:
   1. Mods named in another present mod's `ConflictsWith` are removed.
   2. The cached order in `mods/load_order.json` is reused where its dependencies still hold. The first entry of that file is the game version string.
   3. The remaining mods are added in repeated passes, first honoring optional dependencies, then ignoring them. Ties are ordered by Name, descending at the start; the passes then iterate the list in reverse.
   4. Mods whose dependencies can't be met are marked as failed.

### 1.6 Errors and logs [O]

- `mods/modloader.log` is written by `ModLogger`, which also forwards to the HBS logger channel `"ModLoader"`. The previous run's log is `mods/modloader_previous.log`.
  - It records: which mods were found, "Loading GameMod <Name> <Version>", "Loaded assembly X (vN)", and which Init overload was invoked.
  - It also records the errors: missing DLL, method not found, invoke failure, exception stack traces, dependency failures.
- `mods/HBS/harmony_summary.log` lists every patched method and its patch owners, after load.
- The Unity player log is in persistentDataPath (`output_log.txt` exists there) **[I that ModLogger also lands there through HBS logging]**.
- `ModLoader.FailedToLoadModDefs` holds the mods that failed, and the Mods screen shows their state. A failed mod never stops the game from starting.
- Saves: if `IsSaveAffecting` is true, the mod's Name is written into saves as required. Loading such a save with mods off, or without that mod, triggers the game's missing-mod handling (`GameInstanceSave`). **Recommendation:** set `"IsSaveAffecting": false` for a multiplayer-only mod **[I that this matters; the MP skirmish lobby doesn't use campaign saves]**.

---

## 2. Harmony version

- **[O]** `0Harmony.dll` has assembly version **1.2.0.1** and FileVersion 1.2.0.1. Its metadata runtime is v2.0.50727, so it was built for .NET 3.5. It has no strong name.
- **[O]** `BattleTech_Data/Managed/0Harmony.dll` and `StreamingAssets/data/mods/HBS/0Harmony.dll` have the same bytes (md5 `09cb0a9d...`).
- **[O]** The namespace is `Harmony` and the main class is `Harmony.HarmonyInstance`. The game's own loader calls `HarmonyInstance.Create("ModLoader").PatchAll(...)`.
- API style is **Harmony 1.x**:
  - `using Harmony;`
  - `var h = HarmonyInstance.Create("com.you.modname"); h.PatchAll(Assembly.GetExecutingAssembly());`
  - The attributes are `[HarmonyPatch(typeof(T), "Method")]`, `[HarmonyPrefix]`/`[HarmonyPostfix]`, or methods named `Prefix`/`Postfix`/`Transpiler`.
  - Use `Traverse` (in `Harmony`) for private access.
- **[I]** In patch methods, the parameters `__instance`, `__result`, `__state` and argument names work in 1.2. Private-field injection with `___field` works in Harmony 1.2 as well, but check that it works before relying on it; `Traverse` or `AccessTools` is the safer choice.
- **Do not use the Harmony 2 API** (`HarmonyLib`, `new Harmony(id)`), and **do not use** the Harmony 2 `[HarmonyPatch(nameof(...), MethodType...)]` overloads, unless you confirm they exist in 1.2.

## 3. Target framework and reference assemblies

- **[O]** Unity version: `UnityPlayer.dll` FileVersion is **2018.4.2**. The game runs on `MonoBleedingEdge`, which means the Unity ".NET 4.x Equivalent" scripting runtime.
- **[O]** `Managed/mscorlib.dll` is assembly version **4.0.0.0**, with metadata v4.0.30319. There is **no `netstandard.dll`** in Managed, so the API compatibility level is .NET 4.x, not .NET Standard 2.0. Assembly-CSharp references the v4 runtime.
- **[I]** The safe choice for an SDK-style csproj is **`<TargetFramework>net471</TargetFramework>`**. That is the API level of the Unity 2018.4 4.x profile. Any net4x target produces references to mscorlib 4.0.0.0, but staying on 4.7.1 avoids using APIs Mono doesn't have.
  - Get the targeting pack from `Microsoft.NETFramework.ReferenceAssemblies`, so the build works on any machine.
  - Use C# `LangVersion` 7.3 to 9. That is only syntax; avoid features that need runtime types the target lacks, such as `init`-only setters and records.
  - Do not target net35. Harmony being built for net35 is fine, because a 4.x assembly can reference it.
- Copy the game DLLs into the project's lib folder, or point `GameManaged` at the install. Reference them with `Private=false` so they aren't copied to the output:
  - `Assembly-CSharp.dll`: the game.
  - `0Harmony.dll`: Harmony 1.2.0.1.
  - `UnityEngine.dll` and `UnityEngine.CoreModule.dll`: Unity 2018 splits UnityEngine into modules, and MonoBehaviour, Debug and others live in CoreModule. Add other modules only when needed, such as `UnityEngine.UI.dll` or `UnityEngine.IMGUIModule.dll`.
  - `Newtonsoft.Json.dll`: only if you parse settings with it. The game ships it.
  - Optional: `Assembly-CSharp-firstpass.dll`, `BattleTech.Common.dll`, `HBSNet.dll`, `Google.Protobuf.Unity.dll`, if you touch network messages or data contracts.
- **[I]** Leave `System`, `System.Core` and the rest to the reference-assemblies package. Do not reference the game's mscorlib, unless you choose `NoStdLib`/`DisableImplicitFrameworkReferences` to compile strictly against the Mono BCL. That is optional hardening.

## 4. Is ModTek needed? Multiplayer gating

- **ModTek is not needed. [O]** The built-in loader loads DLLs, invokes the entry point, resolves 0Harmony, and handles dependencies and order. ModTek's resource types (Video, AdvancedJSONMerge, GameTip, SoundBank, DebugSettings) are partly built in too, and are not relevant to a code-only mod.
- **The MP join check is a data hash, not a mod list. [O]**
  - The client handshake sends `Version = VersionInfo.ProductVersion` and `CRC = DataManager.GetMPDefHash()`.
  - The host's server config holds its own `GetMPDefHash()` and a `CompatibleVersions` list.
  - `NetworkServerAuthentication` rejects a client whose CRC is missing or differs, with a "fileMismatch" error (UI string: "File mismatch detected! Are one of the clients modded?"). It also rejects a client whose version is not compatible.
  - `GetMPDefHash()` is an HMAC-SHA256 over the **file contents** of every manifest entry, through the resource locator, of these def types: Ability, Ammunition, AmmunitionBox, Building, Chassis, CombatGameConstants, ComputeShader, DesignMask, HardpointData, HeatSink, JumpJet, Mech, MovementCapabilities, PathingCapabilities, Pilot, TurretChassis, Turret, Upgrade, Vehicle, VehicleChassis, Weapon.
  - The loader's mod list, enabled flag, DLLs and Harmony patches are **not** part of the handshake.
  - The `MPDataHash.mpDataHash` constant is not referenced by any decompiled code found **[O within the available decompile]**.
- **Consequences:**
  - A **code-only** Harmony mod with no `Manifest`/`StreamingAssets` data leaves the CRC unchanged. Modded and unmodded clients would therefore connect to each other **[I]**. The mod must handle a partner without the mod; for example, version-gate its own custom messages or lobby data.
  - If both players run the same mod, the CRC matches anyway.
  - If the mod ships JSON overrides for any of the hashed def types, both sides must have identical files, or the join is rejected **[I that mod manifest entries go into the locator the hash walks, because `FinishLoop` mounts a "ModEntries" addendum]**.
- **`MultiplayerGameVerification` is not a gate. [O]** It is an in-combat desync detector, active only when a network game is running:
  - Stats reporters (mech, turn director, network RNG, combat constants, invocations, attacks) exchange hashes.
  - A mismatch is logged, a `DesyncDetectedMessage` is published, and optionally a dump is uploaded to S3.
  - **[I]** A mod that changes simulation results must behave identically and deterministically on both peers. Otherwise these reporters flag a desync.
- **[O]** Changing the mods-enabled state doesn't block the Multiplayer button. `MainMenu.TryLaunchMultiplayer` only checks login and connectivity.

---

## Templates

### mod.json (`<Documents>/My Games/BattleTech/mods/MyMod/mod.json`)

```json
{
  "Name": "MyMod",
  "Enabled": true,
  "Version": "0.1.0",
  "Author": "you",
  "Description": "Harmony patches for ...",
  "DLL": "MyMod.dll",
  "DLLEntryPoint": "MyMod.Main.Init",
  "IsSaveAffecting": false,
  "LoadImplicitManifest": false,
  "DependsOn": [],
  "Settings": {}
}
```

Entry point: `namespace MyMod { public static class Main { public static void Init(string modDirectory, string settingsJson) { HarmonyInstance.Create("com.you.mymod").PatchAll(Assembly.GetExecutingAssembly()); } } }`. Make it the only public static `Init` in the DLL.

### csproj

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net471</TargetFramework>
    <LangVersion>8.0</LangVersion>
    <AssemblyName>MyMod</AssemblyName>
    <GenerateAssemblyInfo>true</GenerateAssemblyInfo>
    <AppendTargetFrameworkToOutputPath>false</AppendTargetFrameworkToOutputPath>
    <CopyLocalLockFileAssemblies>false</CopyLocalLockFileAssemblies>
    <GameManaged>D:\SteamLibrary\steamapps\common\BATTLETECH\BattleTech_Data\Managed</GameManaged>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Microsoft.NETFramework.ReferenceAssemblies" Version="1.0.3" PrivateAssets="all" />
  </ItemGroup>
  <ItemGroup>
    <Reference Include="Assembly-CSharp"><HintPath>$(GameManaged)\Assembly-CSharp.dll</HintPath><Private>false</Private></Reference>
    <Reference Include="0Harmony"><HintPath>$(GameManaged)\0Harmony.dll</HintPath><Private>false</Private></Reference>
    <Reference Include="UnityEngine"><HintPath>$(GameManaged)\UnityEngine.dll</HintPath><Private>false</Private></Reference>
    <Reference Include="UnityEngine.CoreModule"><HintPath>$(GameManaged)\UnityEngine.CoreModule.dll</HintPath><Private>false</Private></Reference>
    <Reference Include="Newtonsoft.Json"><HintPath>$(GameManaged)\Newtonsoft.Json.dll</HintPath><Private>false</Private></Reference>
  </ItemGroup>
</Project>
```

(Under WSL, `HintPath` can point at `/home/rogerw/projects/Battletech/reference/Managed` instead.)

### Enable checklist

1. Start the game, open Main Menu, then Mods. Turn on "mods enabled", press Save, confirm, and restart.
2. Put `MyMod/mod.json` and `MyMod/MyMod.dll` under `C:\Users\whytw\OneDrive\Documents\My Games\BattleTech\mods\`.
3. After launch, check `mods/modloader.log` for "Loading GameMod MyMod" and "Invoking 'Main.Init(String modDirectory, String settingsJson)'". Check `mods/HBS/harmony_summary.log` for the patched methods.
