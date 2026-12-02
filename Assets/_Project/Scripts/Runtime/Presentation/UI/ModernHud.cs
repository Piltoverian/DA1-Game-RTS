using System.Linq;
using System.Collections;
using System.Collections.Generic;
using ModernWarfare;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.NetCode;
using Unity.Transforms;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

// Small prototype HUD; reuses the existing selection, placement, command dock and camera.
public sealed class ModernHud : MonoBehaviour
{
    public static ModernHud Instance { get; private set; }
    public static bool ChoosingFactions { get; private set; }
    public static bool BlocksInput => ChoosingFactions || Instance != null && (Instance.restarting || Instance.ended);
    public static bool BlocksPointer
    {
        get
        {
            if (!Instance || Mouse.current == null) return false;
            Vector2 p = Mouse.current.position.ReadValue(); p.y = Screen.height - p.y;
            return p.y < 70 || Instance.SidebarRect().Contains(p);
        }
    }
    public bool EnableAI = true;
    string message = "Tinh thach, nhan luc va cong nghe. Chon nguoi hoac cong trinh de giao viec.";
    float nextAI;
    bool attackMoveArmed;
    float attackKeyPressedAt;
    bool framed;
    int localFaction, enemyFaction = 1;
    Vector2 scroll;
    bool restarting;
    bool ended;
    readonly Dictionary<int, List<Entity>> controlGroups = new();
    readonly ModernOpponent opponent = new();
    GUIStyle iconButtonStyle;
    RectTransform commandDock;
    readonly Vector3[] dockCorners = new Vector3[4];
    Rect SidebarRect()
    {
        float bottom = Screen.height - 280;
        if (commandDock)
        {
            commandDock.GetWorldCorners(dockCorners); var canvas = commandDock.GetComponentInParent<Canvas>();
            var camera = canvas && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
            bottom = Screen.height - RectTransformUtility.WorldToScreenPoint(camera, dockCorners[1]).y - 6;
        }
        return new Rect(Screen.width - 310, 90, 305, Mathf.Max(100, bottom - 90));
    }
    bool IconButton(string icon, string label)
    {
        iconButtonStyle ??= new GUIStyle();
        // Explicit drawing also handles Enter Play Mode with domain/scene reload disabled.
        iconButtonStyle.alignment = TextAnchor.MiddleLeft; iconButtonStyle.wordWrap = true; iconButtonStyle.fontSize = 12;
        iconButtonStyle.normal.textColor = Color.white;
        var rect = GUILayoutUtility.GetRect(0, 44, GUILayout.ExpandWidth(true));
        bool clicked = GUI.Button(rect, GUIContent.none, GUIStyle.none);
        var previousColor = GUI.color; var previousContent = GUI.contentColor;
        GUI.color = rect.Contains(Event.current.mousePosition) ? new Color(.23f, .35f, .40f) : new Color(.13f, .21f, .25f);
        GUI.DrawTexture(rect, Texture2D.whiteTexture); GUI.color = Color.white; GUI.contentColor = Color.white;
        ModernUIIcons.Draw(new Rect(rect.x + 5, rect.y + 4, 36, 36), ModernUIIcons.Get(icon));
        GUI.Label(new Rect(rect.x + 50, rect.y + 2, Mathf.Max(1, rect.width - 58), rect.height - 4), label, iconButtonStyle);
        GUI.color = previousColor; GUI.contentColor = previousContent;
        return clicked;
    }
    void Awake() { Instance = this; Application.runInBackground = true; var dock = FindAnyObjectByType<HudCommandDock>(); if (dock) commandDock = dock.GetComponent<RectTransform>(); }
    void OnDestroy() { if (Instance == this) { Instance = null; ChoosingFactions = false; } }
    void Update()
    {
        if (restarting) return;
        var world = World.DefaultGameObjectInjectionWorld;
        if (world != null && world.IsCreated && !ChoosingFactions && GameManager.Instance != null && SelectHelper.TryGetLocalPlayerId(out int groupOwner))
            HandleGroups(world.EntityManager, groupOwner);
        if (!framed && world != null && world.IsCreated && Camera.main && GameManager.Instance != null && SelectHelper.TryGetLocalPlayerId(out int viewer))
        {
            using var baseQuery = world.EntityManager.CreateEntityQuery(typeof(MainBaseTag), typeof(EntityOwner), typeof(LocalTransform));
            using var all = baseQuery.ToEntityArray(Allocator.Temp);
            foreach (var e in all)
                if (world.EntityManager.GetComponentData<EntityOwner>(e).PlayerID == viewer)
                {
                    var camera = Camera.main;
                    camera.transform.position = (Vector3)world.EntityManager.GetComponentData<LocalTransform>(e).Position - camera.transform.forward * 60;
                    var setup = camera.GetComponent<IsometricTerrainCamera>(); if (setup) { setup.size = 23; setup.Apply(); }
                    framed = true; break;
                }
        }
        if (world != null && world.IsCreated && !world.IsClient() && Camera.main && GameManager.Instance != null)
        {
            if (Keyboard.current != null && !GameplayInputGate.IsEditingText)
            {
                if (Keyboard.current.aKey.wasPressedThisFrame) { attackKeyPressedAt = Time.unscaledTime; attackMoveArmed = false; }
                // Tap A for attack-move; holding A to pan must not arm an order.
                if (Keyboard.current.aKey.wasReleasedThisFrame && Time.unscaledTime - attackKeyPressedAt <= .2f) attackMoveArmed = true;
            }
            if (attackMoveArmed && Mouse.current != null && Mouse.current.rightButton.wasPressedThisFrame && !GameplayInputGate.IsPointerOverUI())
            {
                var ray = Camera.main.ScreenPointToRay(Mouse.current.position.ReadValue());
                var plane = new Plane(Vector3.up, Vector3.zero);
                if (plane.Raycast(ray, out float distance) && SelectHelper.TryGetLocalPlayerId(out int player))
                    foreach (var person in SelectHelper.GetAllSelectedEntitiesByplayerID(player))
                    {
                        var request = world.EntityManager.CreateEntity();
                        world.EntityManager.AddComponentData(request, new AttackMoveOrder { Player = player, Person = person, Goal = ray.GetPoint(distance) });
                    }
                attackMoveArmed = false; message = "Da giao danh di chuyen; lenh di chuyen moi se huy.";
            }
        }
        if (world == null || !world.IsCreated || world.IsClient() || world.IsServer() || !EnableAI) return;
        if (Time.time < nextAI) return; nextAI = Time.time + 2;
        var em = world.EntityManager;
        using var q = em.CreateEntityQuery(typeof(PlayerBootstrapState));
        if (q.CalculateEntityCount() == 1 && q.GetSingleton<PlayerBootstrapState>().Phase == PlayerBootstrapPhase.Ready && !ModernRules.Finished(em))
            opponent.Tick(em, 2, Time.timeSinceLevelLoad);
    }
    void OnGUI()
    {
        var world = World.DefaultGameObjectInjectionWorld;
        if (world == null || !world.IsCreated) return;
        var em = world.EntityManager;
        if (!ModernRules.TryRules(em, out var rules)) return;
        ChoosingFactions = rules.WaitingForSelection && !world.IsClient();
        if (ChoosingFactions) { FactionMenu(em, rules); return; }
        int player = 1; if (GameManager.Instance != null) SelectHelper.TryGetLocalPlayerId(out player);
        PlayerContextHelper.GetPlayerResourceByType(em, player, ResourceType.Gold, out float crystal);
        int hqs = 0;
        using (var q = em.CreateEntityQuery(typeof(MainBaseTag), typeof(EntityOwner), typeof(EntityHealth), typeof(BuildingConstruction)))
        using (var all = q.ToEntityArray(Allocator.Temp))
            foreach (var e in all) if (em.GetComponentData<EntityOwner>(e).PlayerID == player && ModernRules.Completed(em, e)) hqs++;
        GUI.Box(new Rect(5, 5, Screen.width - 10, 60), "");
        float cellWidth = (Screen.width - 30) / 3f;
        ModernUIIcons.Draw(new Rect(15, 8, 25, 25), ModernUIIcons.Get("CrystalMine"));
        GUI.Label(new Rect(47, 10, cellWidth - 35, 24), $"Tinh thach: {crystal:0} T");
        ModernUIIcons.Draw(new Rect(15 + cellWidth, 8, 25, 25), ModernUIIcons.Get("Recruit"));
        GUI.Label(new Rect(47 + cellWidth, 10, cellWidth - 35, 24), $"Nhan luc: {ModernRules.ReservedPopulation(em, player)}/{rules.PopulationLimit}");
        ModernUIIcons.Draw(new Rect(15 + cellWidth * 2, 8, 25, 25), ModernUIIcons.Get("Headquarters"));
        GUI.Label(new Rect(47 + cellWidth * 2, 10, cellWidth - 35, 24), $"So chi huy: {hqs}");
        string notice = message;
        if (PlayerContextHelper.GetPlayerContextEntity(em, player, out var noticePlayer, out _) == FunctionResult.Success && em.HasComponent<PlayerNotice>(noticePlayer))
        { var alert = em.GetComponentData<PlayerNotice>(noticePlayer); if (alert.Until > world.Time.ElapsedTime) notice = alert.Text.ToString(); }
        GUI.Label(new Rect(15, 34, Screen.width - 30, 24), notice);
        using (var q = em.CreateEntityQuery(typeof(MatchResult)))
            if (q.CalculateEntityCount() == 1 && q.GetSingleton<MatchResult>().Finished)
            {
                var result = q.GetSingleton<MatchResult>();
                ended = true;
                GUI.Box(new Rect(Screen.width / 2 - 180, 80, 360, 145), result.Winner < 0 ? "HOA" : result.Winner == player ? "CHIEN THANG" : "THAT BAI");
                if (GUI.Button(new Rect(Screen.width / 2 - 120, 135, 240, 30), "CHOI LAI / CHON PHE")) RestartMatch();
                if (GUI.Button(new Rect(Screen.width / 2 - 120, 175, 240, 30), "THOAT")) Application.Quit();
                return;
            }
        var sidebar = SidebarRect();
        var previousColor = GUI.color; GUI.color = new Color(.035f, .065f, .085f, .97f); GUI.DrawTexture(sidebar, Texture2D.whiteTexture); GUI.color = previousColor;
        GUILayout.BeginArea(sidebar, GUI.skin.box);
        scroll = GUILayout.BeginScrollView(scroll);
        GUILayout.Label("NHAN LUC / CONG NGHE");
        GUILayout.Label("Keo chon; chuot phai: di / dao / xay / danh.");
        GUILayout.Label("Xay va tuyen: bang lenh phia duoi.");
        GUILayout.Label("Cham A roi chuot phai: danh di chuyen / di theo.");
        GUILayout.Label("Ctrl+0..9: gan nhom; 0..9: chon nhom.");
        GUILayout.Label("Lia map: giu chuot giua / WASD / phim mui ten.");
        GUILayout.Label("Shift: lia nhanh; cuon chuot: zoom.");
        if (GameManager.Instance == null) { GUILayout.EndScrollView(); GUILayout.EndArea(); return; }
        var selected = SelectHelper.GetAllSelectedEntitiesByplayerID(player);
        if (selected.Count > 0)
        {
            var representative = selected[0];
            var portraitRect = GUILayoutUtility.GetRect(78, 78);
            ModernUIIcons.Draw(new Rect(portraitRect.x, portraitRect.y, 78, 78), EntityPresentation.Icon(em, representative));
        }
        if (ResourceInspection.TryGet(out var mine))
        {
            int active = 0, assigned = 0;
            using var mineQuery = em.CreateEntityQuery(typeof(Person), typeof(WorkerGatherData), typeof(EntityOwner)); using var allMiners = mineQuery.ToEntityArray(Allocator.Temp);
            foreach (var miner in allMiners)
            {
                var gather = em.GetComponentData<WorkerGatherData>(miner);
                if (em.GetComponentData<EntityOwner>(miner).PlayerID == player && gather.TargetNode == mine)
                { assigned++; if (gather.State == WorkerGatherState.Gathering) active++; }
            }
            GUILayout.Label($"Mo Tinh thach: {em.GetComponentData<ResourceNodeData>(mine).Amount} T | Dang dao {active}/6 | Duoc giao {assigned}");
            GUI.enabled = !world.IsClient() && !world.IsServer();
            if (GUILayout.Button("+ Tan binh ranh gan nhat")) message = Staffing.AllocateMiner(em, player, mine) ? "Da giao khai thac tu bang phan bo." : "Khong co tan binh ranh duoc phep phan bo.";
            if (GUILayout.Button("- Mot nguoi do bang phan bo giao"))
                foreach (var miner in allMiners)
                    if (em.GetComponentData<EntityOwner>(miner).PlayerID == player && !em.GetComponentData<Person>(miner).DirectOrder
                        && em.GetComponentData<WorkerGatherData>(miner).TargetNode == mine)
                    { CommandQueue.DeactiveAllAbility(em, miner); Staffing.Release(em, miner); break; }
            GUI.enabled = true;
        }
        var first = selected.FirstOrDefault(e => em.HasComponent<Person>(e));
        if (first != Entity.Null)
        {
            var p = em.GetComponentData<Person>(first); var hp = em.GetComponentData<EntityHealth>(first);
            GUILayout.Label($"HP {hp.CurrentHP:0}/{hp.MaxHP:0} | {p.Profession}");
            GUILayout.Label($"Nhiem vu: {p.Assignment} {p.Status}");
            if (p.HealingTarget != Entity.Null) GUILayout.Label("Dang hoi HP cho nguoi #" + p.HealingTarget.Index);
            if (p.Assignment == Assignment.Training) GUILayout.Label($"Con {p.Remaining:0.0}s sau khi den Doanh trai");
            if (em.HasComponent<WorkerGatherData>(first))
            {
                var g = em.GetComponentData<WorkerGatherData>(first);
                if (em.IsComponentEnabled<WorkerGatherData>(first)) GUILayout.Label($"{g.State} | Dang mang {g.CarryAmount}/10 T");
            }
            GUI.enabled = !world.IsClient() && !world.IsServer();
            foreach (Profession career in System.Enum.GetValues(typeof(Profession)))
            {
                string label = career == Profession.Recruit ? $"Ve tan binh - 0 T / {rules.RevertSeconds:0.#}s" : $"Hoc {career} - {rules.CareerCost} T / {rules.LearnSeconds:0.#}-{rules.ChangeSeconds:0.#}s";
                if (IconButton(career.ToString(), label))
                {
                    int done = 0;
                    foreach (var person in selected)
                    {
                        var facility = NearestBarracks(em, player, person);
                        if (ModernRules.Train(em, player, person, facility, career)) done++;
                    }
                    message = done > 0 ? $"Da giao {done} nguoi den Doanh trai; chi tinh gio khi den noi."
                        : "Khong the huan luyen: kiem tra tien, nghe cu, Doanh trai va quyen so huu.";
                }
            }
            if (p.Profession == Profession.Combat && GUILayout.Button("Len xe trong gan nhat"))
            {
                int boarded = 0;
                foreach (var person in selected)
                {
                    using var vehicleQuery = em.CreateEntityQuery(typeof(Vehicle), typeof(EntityOwner), typeof(LocalTransform));
                    using var availableVehicles = vehicleQuery.ToEntityArray(Allocator.Temp);
                    var vehicle = availableVehicles.Where(e => em.GetComponentData<EntityOwner>(e).PlayerID == player && ModernRules.Alive(em, e)
                        && Vehicles.Occupants(em, e, true) < Vehicles.Seats(em, e))
                        .OrderBy(e => math.distancesq(em.GetComponentData<LocalTransform>(person).Position, em.GetComponentData<LocalTransform>(e).Position)).FirstOrDefault();
                    if (vehicle != Entity.Null && Vehicles.Board(em, player, person, vehicle)) boarded++;
                }
                message = boarded > 0 ? $"Da giu {boarded} ghe; nguoi phai di den xe." : "Khong co ghe trong / can nghe Chien dau.";
            }
            if (p.Profession == Profession.Combat && !p.AntiTank && IconButton("AntiTankPerson", $"Chong tang - {rules.AntiTankCost} T / {rules.AntiTankSeconds:0.#}s"))
            {
                int count = 0;
                foreach (var person in selected)
                    if (ModernRules.TrainAntiTank(em, player, person, NearestBarracks(em, player, person, false))) count++;
                message = count > 0 ? $"Da giao {count} nguoi di hoc chong tang." : "Can Doanh trai, 40 T va bo binh Chien dau.";
            }
            if (p.Profession == Profession.Combat && GUILayout.Button($"Chiem xe dich trong gan nhat ({rules.CaptureSeconds:0.#}s)"))
            {
                using var vehicleQuery = em.CreateEntityQuery(typeof(Vehicle), typeof(EntityOwner), typeof(LocalTransform)); using var allVehicles = vehicleQuery.ToEntityArray(Allocator.Temp);
                var target = allVehicles.Where(e => !PlayerContextHelper.AreAllies(em, player, em.GetComponentData<EntityOwner>(e).PlayerID)
                    && ModernRules.Alive(em, e) && FogOrderRules.IsVisible(em, player, e) && Vehicles.Occupants(em, e, true) == 0)
                    .OrderBy(e => math.distancesq(em.GetComponentData<LocalTransform>(first).Position, em.GetComponentData<LocalTransform>(e).Position)).FirstOrDefault();
                int count = 0; if (target != Entity.Null) foreach (var person in selected) if (Maintenance.BeginCapture(em, player, person, target)) count++;
                message = count > 0 ? $"Da giao {count} nguoi chiem xe; can du to lai dung canh lien tuc." : "Can xe dich trong da phat hien va nguoi Chien dau.";
            }
            if (GUILayout.Button("Cho phep phan bo lai"))
                foreach (var person in selected)
                    if (em.HasComponent<Person>(person))
                    { var data = em.GetComponentData<Person>(person); data.DirectOrder = false; em.SetComponentData(person, data); }
            if (GUILayout.Button("Dung / roi viec / huy hoc"))
                foreach (var person in selected)
                    if (em.HasComponent<Person>(person))
                    {
                        CommandQueue.DeactiveAllAbility(em, person); MovementAgentAPI.PauseAgent(em, person);
                        Staffing.Release(em, person);
                    }
            GUI.enabled = true;
        }
        var facilitySelected = selected.FirstOrDefault(e => em.HasComponent<ModernStructure>(e));
        if (facilitySelected != Entity.Null)
        {
            var type = em.GetComponentData<ModernStructure>(facilitySelected).Kind; int capacity = Staffing.Capacity(type);
            GUILayout.Label(type.ToString());
            if (capacity > 0)
            {
                GUILayout.Label($"Nhan vien: {Staffing.Count(em, facilitySelected)}/{capacity}; dang den: {Staffing.Count(em, facilitySelected, false) - Staffing.Count(em, facilitySelected)}");
                GUI.enabled = !world.IsClient() && !world.IsServer();
                if (GUILayout.Button("+ Nguoi dung nghe, ranh gan nhat"))
                    message = Staffing.AllocateOne(em, player, facilitySelected) ? "Da giu cho va giao viec."
                        : "Thieu nguoi dung nghe / cho trong. Can tu huan luyen; khong lay nguoi co lenh truc tiep.";
                if (GUILayout.Button("- Tra mot nguoi ve du bi"))
                {
                    using var staffQuery = em.CreateEntityQuery(typeof(Person), typeof(EntityOwner));
                    using var allStaff = staffQuery.ToEntityArray(Allocator.Temp);
                    foreach (var staff in allStaff)
                        if (em.GetComponentData<EntityOwner>(staff).PlayerID == player && em.GetComponentData<Person>(staff).Facility == facilitySelected)
                        { Staffing.Release(em, staff); break; }
                }
                GUI.enabled = true;
                if (type == Structure.Workshop)
                {
                    GUILayout.Label("Xuong 0 nguoi: dung; 1: 100%; 2: 150%.");
                    if (em.HasComponent<WorkshopMode>(facilitySelected))
                    {
                        var mode = em.GetComponentData<WorkshopMode>(facilitySelected);
                        bool repair = GUILayout.Toggle(mode.Repair, "Sua xe gan Xuong (20 HP/s, 1 T/10 HP)");
                        if (repair != mode.Repair) em.SetComponentData(facilitySelected, new WorkshopMode { Repair = repair });
                        if (repair) GUILayout.Label("Hang che tao tam dung khi sua xe.");
                    }
                    if (em.HasBuffer<VehicleJob>(facilitySelected))
                    {
                        var jobs = em.GetBuffer<VehicleJob>(facilitySelected);
                        GUILayout.Label(jobs.IsEmpty ? "Hang che tao trong" : $"Hang: {jobs.Length} | {jobs[0].Kind}: {jobs[0].Remaining:0}s" + (Staffing.Count(em, facilitySelected) == 0 ? " - THIEU NGUOI" : ""));
                    }
                    GUI.enabled = !world.IsClient() && !world.IsServer();
                    if (IconButton("LightVehicle", $"Che tao xe nhe - {rules.LightCost} T / {rules.LightSeconds:0.#}s")) message = Vehicles.Queue(em, player, facilitySelected, VehicleKind.Light) ? "Da dat che tao; xe se xuat xuong trong." : "Can Co gioi co ban, tien, va hang trong.";
                    if (IconButton("Tank", $"Che tao xe tang - {rules.TankCost} T / {rules.TankSeconds:0.#}s")) message = Vehicles.Queue(em, player, facilitySelected, VehicleKind.Tank) ? "Da dat che tao; can to lai rieng." : "Can Co gioi hang nang, tien, va hang trong.";
                    GUI.enabled = true;
                }
                if (type == Structure.Tent)
                {
                    using var traineeQuery = em.CreateEntityQuery(typeof(Person)); using var trainees = traineeQuery.ToEntityArray(Allocator.Temp);
                    foreach (var trainee in trainees)
                    {
                        var data = em.GetComponentData<Person>(trainee);
                        if (data.Facility == facilitySelected && data.Assignment == Assignment.Training)
                            GUILayout.Label($"#{trainee.Index}: {data.TrainingFor}, {data.Remaining:0}s");
                    }
                }
            }
        }
        var selectedVehicle = selected.FirstOrDefault(e => em.HasComponent<Vehicle>(e));
        if (selectedVehicle != Entity.Null)
        {
            var vehicle = em.GetComponentData<Vehicle>(selectedVehicle);
            int crew = Vehicles.Occupants(em, selectedVehicle, false), seats = Vehicles.Seats(em, selectedVehicle);
            GUILayout.Label($"{vehicle.Kind}: To van hanh {crew}/{seats}" + (crew < seats ? " - KHONG THE BAN" : ""));
            GUILayout.Label(vehicle.Switching > 0 ? $"Chuyen che do {vehicle.Switching:0.0}s" : vehicle.Recovery ? "THU HOI - KHONG BAN" : "Chien dau");
            GUI.enabled = !world.IsClient() && !world.IsServer();
            if (GUILayout.Button("Xuong xe")) message = Vehicles.Exit(em, player, selectedVehicle) > 0 ? "Dang xuong xe." : "Chua co nguoi / khong co vi tri thoat an toan.";
            if (Vehicles.Mechanized(em, player) && GUILayout.Button("Bat/tat thu hoi (can nghien cuu)"))
                message = Vehicles.ToggleRecovery(em, player, selectedVehicle) ? "Dang chuyen che do, khong the doi lien tuc." : "Can xe tang, to lai va cong nghe Thu hoi.";
            GUI.enabled = true;
        }
        if (PlayerContextHelper.GetPlayerContextEntity(em, player, out var contextEntity, out _) == FunctionResult.Success && em.HasComponent<ResearchProgress>(contextEntity))
        {
            var research = em.GetComponentData<ResearchProgress>(contextEntity);
            GUILayout.Label($"NGHIEN CUU: {research.Staff}/3 nguoi toan phe");
            GUILayout.Label(research.Active == Technology.None ? $"Co ban: {research.Basic} | Hang nang: {research.Heavy}"
                : $"{research.Active}: {research.Remaining:0}s (1 nguoi)" + (research.Staff == 0 ? " - THIEU NGUOI" : ""));
            GUI.enabled = !world.IsClient() && !world.IsServer();
            if (IconButton("LightVehicle", $"Co gioi co ban - {rules.BasicCost} T / {rules.BasicSeconds:0.#}s"))
                message = Staffing.StartResearch(em, player, Technology.BasicMechanization) ? "Da bat dau nghien cuu." : "Can Phong nghien cuu, du tien va hang trong.";
            if (IconButton("Tank", $"Co gioi hang nang - {rules.HeavyCost} T / {rules.HeavySeconds:0.#}s"))
                message = Staffing.StartResearch(em, player, Technology.HeavyMechanization) ? "Da bat dau nghien cuu." : "Can Co gioi co ban, Phong nghien cuu, du tien va hang trong.";
            if (GUILayout.Button("Huy nghien cuu - hoan 50%")) Staffing.CancelResearch(em, player);
            if (Vehicles.Mechanized(em, player) && IconButton("Workshop", $"Thu hoi xe - {rules.RecoveryCost} T / {rules.RecoverySeconds:0.#}s"))
                message = Staffing.StartResearch(em, player, Technology.Recovery) ? "Da dat nghien cuu Thu hoi." : "Can phong nghien cuu, du tien va hang trong.";
            GUI.enabled = true;
        }
        GUI.enabled = !world.IsClient() && !world.IsServer();
        if (GUILayout.Button("DAU HANG")) { var request = em.CreateEntity(); em.AddComponentData(request, new SurrenderRequest { Player = player }); }
        GUI.enabled = true;
        GUILayout.EndScrollView(); GUILayout.EndArea();
    }
    void FactionMenu(EntityManager em, Rules rules)
    {
        GUI.Box(new Rect(0, 0, Screen.width, Screen.height), "");
        float menuHeight = Mathf.Min(560, Screen.height - 20);
        GUILayout.BeginArea(new Rect(Screen.width / 2 - 330, Screen.height / 2 - menuHeight / 2, 660, menuHeight), GUI.skin.box);
        GUILayout.Label("MODERN WARFARE RTS - CHON PHE");
        GUILayout.BeginHorizontal();
        var factionArt = GUILayoutUtility.GetRect(96, 96, GUILayout.ExpandWidth(true));
        ModernUIIcons.Draw(new Rect(factionArt.x + factionArt.width * .25f - 44, factionArt.y, 88, 88), ModernUIIcons.Get("Tank"));
        ModernUIIcons.Draw(new Rect(factionArt.x + factionArt.width * .75f - 44, factionArt.y, 88, 88), ModernUIIcons.Get("Tent"));
        GUILayout.EndHorizontal();
        string[] names = { "A - Lien doan Co gioi", "B - Doi Vien chinh Co dong" };
        GUILayout.Label("Ban"); localFaction = GUILayout.SelectionGrid(localFaction, names, 2);
        GUILayout.Label("Doi thu (duoc chon trung phe)"); enemyFaction = GUILayout.SelectionGrid(enemyFaction, names, 2);
        GUILayout.Label("A: nghien cuu Thu hoi, rut xe tang 1 nguoi o 80% toc do; len/xuong nhanh gan Xuong. Danh doi: phan bo to lai va nguoi che tao.");
        GUILayout.Label("B: toi da 2 Leu tap ket, can 1 Chien dau van hanh; chuyen nghe tien tuyen cham hon 50%. Danh doi: dau tu cong trinh de bi tap kich.");
        EnableAI = GUILayout.Toggle(EnableAI, "Dau AI (bo chon de thu tu do)");
        GUILayout.Label("Muc tieu: pha toan bo So chi huy da hoan thanh cua doi thu.");
        using var playersQuery = em.CreateEntityQuery(typeof(PlayerContext)); using var players = playersQuery.ToEntityArray(Allocator.Temp);
        GUI.enabled = players.Length == 2;
        if (GUILayout.Button("BAT DAU TRAN"))
        {
            foreach (var player in players)
            {
                var context = em.GetComponentData<PlayerContext>(player);
                int choice = context.PlayerId == 1 ? localFaction : enemyFaction;
                context.CivID = choice == 0 ? "mw.mechanized" : "mw.expeditionary"; em.SetComponentData(player, context);
            }
            using var bindingsQuery = em.CreateEntityQuery(typeof(PlayerContextBinding)); using var bindings = bindingsQuery.ToEntityArray(Allocator.Temp);
            foreach (var entity in bindings)
            {
                var binding = em.GetComponentData<PlayerContextBinding>(entity);
                binding.CivID = (binding.PlayerId == 1 ? localFaction : enemyFaction) == 0 ? "mw.mechanized" : "mw.expeditionary";
                binding.Applied = true; em.SetComponentData(entity, binding);
            }
            using var rulesQuery = em.CreateEntityQuery(typeof(Rules)); rules.WaitingForSelection = false; em.SetComponentData(rulesQuery.GetSingletonEntity(), rules);
            ChoosingFactions = false;
        }
        GUILayout.EndArea();
    }
    void HandleGroups(EntityManager em, int owner)
    {
        var keyboard = Keyboard.current; if (keyboard == null || GameplayInputGate.IsEditingText || ModernRules.Finished(em)) return;
        var digits = new[] { keyboard.digit0Key, keyboard.digit1Key, keyboard.digit2Key, keyboard.digit3Key, keyboard.digit4Key,
            keyboard.digit5Key, keyboard.digit6Key, keyboard.digit7Key, keyboard.digit8Key, keyboard.digit9Key };
        for (int i = 0; i < digits.Length; i++)
        {
            if (!digits[i].wasPressedThisFrame) continue;
            if (keyboard.leftCtrlKey.isPressed || keyboard.rightCtrlKey.isPressed)
            { controlGroups[i] = SelectHelper.GetAllSelectedEntitiesByplayerID(owner); message = $"Da gan nhom {i}: {controlGroups[i].Count} doi tuong."; }
            else if (controlGroups.TryGetValue(i, out var group))
            {
                using var q = em.CreateEntityQuery(typeof(Selected), typeof(EntityOwner)); using var selected = q.ToEntityArray(Allocator.Temp);
                foreach (var e in selected) if (em.GetComponentData<EntityOwner>(e).PlayerID == owner) em.SetComponentEnabled<Selected>(e, false);
                group.RemoveAll(e => !ModernRules.Alive(em, e) || !em.IsEnabled(e) || !CommandAuthority.CanControl(em, owner, e));
                foreach (var e in group) if (em.HasComponent<Selected>(e)) em.SetComponentEnabled<Selected>(e, true);
                message = $"Nhom {i}: {group.Count} doi tuong.";
            }
        }
    }
    public void RestartMatch() { if (!restarting) StartCoroutine(Restart()); }
    IEnumerator Restart()
    {
        if (restarting) yield break;
        restarting = true; Time.timeScale = 1; ResourceInspection.Clear();
        string scenePath = SceneManager.GetActiveScene().path;
        yield return null;
        var oldWorld = World.DefaultGameObjectInjectionWorld;
        if (oldWorld != null && oldWorld.IsCreated) { ScriptBehaviourUpdateOrder.RemoveWorldFromCurrentPlayerLoop(oldWorld); oldWorld.Dispose(); }
        World.DefaultGameObjectInjectionWorld = null; DefaultWorldInitialization.Initialize("Default World", false);
#if UNITY_EDITOR
        UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(scenePath, new LoadSceneParameters(LoadSceneMode.Single));
#else
        SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
#endif
    }
    public static Entity NearestBarracks(EntityManager em, int player, Entity person, bool allowTent = true)
    {
        if (!em.HasComponent<LocalTransform>(person)) return Entity.Null;
        Entity best = Entity.Null; float distance = float.MaxValue;
        using var q = em.CreateEntityQuery(typeof(ModernStructure), typeof(EntityOwner), typeof(LocalTransform));
        using var all = q.ToEntityArray(Allocator.Temp);
        foreach (var e in all)
        {
            var kind = em.GetComponentData<ModernStructure>(e).Kind;
            bool tent = allowTent && kind == Structure.Tent && PlayerContextHelper.GetContextData(em, player, out var context) == FunctionResult.Success && context.CivID == "mw.expeditionary";
            if ((kind != Structure.Barracks && !tent) || !ModernRules.Completed(em, e)
                || em.GetComponentData<EntityOwner>(e).PlayerID != player) continue;
            float d = math.distancesq(em.GetComponentData<LocalTransform>(e).Position, em.GetComponentData<LocalTransform>(person).Position);
            if (d < distance) { best = e; distance = d; }
        }
        return best;
    }
}
