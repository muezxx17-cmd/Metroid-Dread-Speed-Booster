using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;
using Cinemachine;

// Four original 2.5D sectors made for Velocity Core. The existing robot, its
// animations, movement, charge and dash effects are retained.
[DefaultExecutionOrder(50)]
public sealed class VelocityCampaign : MonoBehaviour
{
    private sealed class Drone
    {
        public Transform body, eye;
        public Vector3 home;
        public float range, speed, phase, shotAt, hurtUntil;
        public int hp, maxHp, kind;
        public bool defeated;
    }
    private sealed class Cell { public Transform body; public Vector3 home; public bool claimed; }
    private sealed class Hazard { public Bounds bounds; public Transform visual; public float phase; public bool timed; }
    private sealed class Lift { public Transform body; public Vector3 home; public float amplitude, phase; public Vector3 previous; }
    private sealed class Bolt { public Transform body; public Vector3 velocity; public float ttl; public bool hostile; }

    private static readonly string[] Titles = { "01  /  ARRIVAL DOCK", "02  /  COOLANT WORKS", "03  /  SIGNAL VAULT", "04  /  HEART OF THE STATION" };
    private static readonly string[] Hints = {
        "Recover the power cells. FIRE to disable sentries.",
        "Cross the coolant channels. Time the surge fields.",
        "Explore the upper decks. Disable the signal guards.",
        "Destroy the Core Warden. Reach the evacuation gate."
    };
    private static readonly Color[] Accent = {
        new Color(.15f,.8f,.95f), new Color(.24f,.94f,.65f),
        new Color(.72f,.43f,1f), new Color(1f,.48f,.18f)
    };
    private const int MaxHealth = 6;
    private const int Ground = 7;
    private const float FloorY = 0f;

    private MovementInput player;
    private SpeedBooster booster;
    private CharacterController controller;
    private Camera cam;
    private Light keyLight;
    private CampaignArt art;
    private Transform map, scenery, gate, checkpoint, checkpointLamp;
    private Material hull, trim, back, glow, orange, cold, white, enemyShell, enemyEye, safeGlow;
    private readonly List<Material> mats = new List<Material>();
    private readonly List<Drone> drones = new List<Drone>();
    private readonly List<Cell> cells = new List<Cell>();
    private readonly List<Hazard> hazards = new List<Hazard>();
    private readonly List<Lift> lifts = new List<Lift>();
    private readonly List<Bolt> bolts = new List<Bolt>();
    private int sector, hp, foundCells, totalCells, enemiesLeft;
    private float length, invulnerableUntil, nextShot, sectorStarted, noticeUntil, lastHudAt;
    private Vector3 spawn, respawn, cameraPosition, previousPlayer;
    private bool checkpointSaved, gateOpen, complete, shifting, active, snapCamera;
    private Canvas canvas;
    private RectTransform hudRoot, healthFill, progressFill;
    private Text title, status, tip, notice, bossText;
    private Font font;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Install()
    {
        if (FindObjectOfType<VelocityCampaign>() != null) return;
        var movement = FindObjectOfType<MovementInput>();
        if (movement == null || movement.GetComponent<SpeedBooster>() == null) return;
        if (UnityEngine.SceneManagement.SceneManager.GetActiveScene().name != "Mix and Jam") return;
        new GameObject("Velocity Core - Campaign").AddComponent<VelocityCampaign>();
    }

    private void Start()
    {
        player = FindObjectOfType<MovementInput>();
        if (player == null) { enabled = false; return; }
        booster = player.GetComponent<SpeedBooster>();
        controller = player.GetComponent<CharacterController>();
        cam = Camera.main;
        if (booster == null || controller == null || cam == null) { enabled = false; return; }

        // The original test room stays untouched in the source scene. Only the
        // running campaign hides its old environment; the original player and camera remain.
        foreach (var root in gameObject.scene.GetRootGameObjects())
        {
            if (root.name == "Level" || root.name == "Env" || root.name == "Global Volume" || root.name == "Light")
                root.SetActive(false);
        }
        var brain = cam.GetComponent<CinemachineBrain>();
        if (brain != null) brain.enabled = false;
        foreach (var virtualCamera in FindObjectsOfType<CinemachineVirtualCameraBase>()) virtualCamera.enabled = false;
        cam.orthographic = true;
        cam.orthographicSize = 4.8f;
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.nearClipPlane = .15f;
        cam.farClipPlane = 75;
        cam.transform.rotation = Quaternion.Euler(4f, 0, 0);
        var urp = cam.GetUniversalAdditionalCameraData();
        if (urp != null) urp.renderPostProcessing = false;
        if (Application.isMobilePlatform) { QualitySettings.vSyncCount = 0; Application.targetFrameRate = 60; }
        RenderSettings.fog = false;
        RenderSettings.ambientMode = AmbientMode.Flat;
        RenderSettings.ambientLight = new Color(.42f,.46f,.52f);

        foreach (var light in FindObjectsOfType<Light>())
            if (light.type == LightType.Directional) { keyLight = light; break; }
        if (keyLight == null)
        {
            var go = new GameObject("Campaign key");
            go.transform.SetParent(transform);
            keyLight = go.AddComponent<Light>();
            keyLight.type = LightType.Directional;
        }
        keyLight.transform.rotation = Quaternion.Euler(42,-32,0);
        keyLight.color = new Color(.87f,.93f,1f);
        keyLight.intensity = 1.15f;
        keyLight.shadows = LightShadows.None;
        art = Resources.Load<CampaignArt>("VelocityCampaignArt");
        BuildHud();
        sector = Mathf.Clamp(PlayerPrefs.GetInt("VelocityCore.CampaignSector",0),0,Titles.Length-1);
        LoadSector(sector);
        active = true;
    }

    private Material MakeMaterial(Color color, bool emissive=false, float metallic=.1f)
    {
        Shader shader = art != null && art.metalTemplate != null ? art.metalTemplate.shader : Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) shader = Shader.Find("Standard");
        var m = new Material(shader);
        m.color = color;
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor",color);
        if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic",metallic);
        if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness",.35f);
        if (emissive) { m.EnableKeyword("_EMISSION"); m.SetColor("_EmissionColor",color*1.6f); }
        mats.Add(m);
        return m;
    }
    private void CreatePalette()
    {
        Color a = Accent[sector];
        hull = MakeMaterial(Color.Lerp(new Color(.15f,.19f,.24f),a,.12f),false,.35f);
        trim = MakeMaterial(new Color(.27f,.32f,.39f),false,.4f);
        back = MakeMaterial(Color.Lerp(new Color(.07f,.09f,.13f),a,.075f));
        glow = MakeMaterial(a,true);
        orange = MakeMaterial(new Color(1,.27f,.08f),true);
        cold = MakeMaterial(new Color(.09f,.65f,1f),true);
        white = MakeMaterial(new Color(.82f,.92f,1f),true);
        enemyShell = MakeMaterial(new Color(.20f,.15f,.19f),false,.5f);
        enemyEye = MakeMaterial(new Color(1,.12f,.24f),true);
        safeGlow = MakeMaterial(new Color(.1f,1,.6f),true);
        cam.backgroundColor = Color.Lerp(new Color(.012f,.018f,.03f),a,.055f);
    }

    private Transform Empty(string name, Transform parent, Vector3 pos)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent,false);
        go.transform.localPosition=pos;
        return go.transform;
    }
    private Transform Shape(string name, Transform parent, PrimitiveType type, Vector3 position, Vector3 size, Material mat, bool solid=false)
    {
        var go=GameObject.CreatePrimitive(type);
        go.name=name;
        go.transform.SetParent(parent,false);
        go.transform.localPosition=position;
        go.transform.localScale=size;
        var rend=go.GetComponent<MeshRenderer>();
        rend.sharedMaterial=mat;
        rend.shadowCastingMode=ShadowCastingMode.Off;
        rend.receiveShadows=false;
        Collider col=type==PrimitiveType.Cube ? (Collider)go.GetComponent<BoxCollider>() : type==PrimitiveType.Sphere ? (Collider)go.GetComponent<SphereCollider>() : go.GetComponent<CapsuleCollider>();
        if(col==null) col=go.GetComponent<Collider>();
        if(go.GetComponent<MeshFilter>()==null) Debug.LogWarning("Campaign primitive mesh missing");
        if(solid) go.layer=Ground;
        else if(col!=null) { col.enabled=false; Destroy(col); }
        return go.transform;
    }
    private Transform Box(string name, Transform parent, Vector3 p, Vector3 s, Material m, bool solid=false)
        => Shape(name,parent,PrimitiveType.Cube,p,s,m,solid);
    private void Strip(string name, Transform parent, Vector3 p, Vector3 s, Material m)
        => Box(name,parent,p,s,m);
    private void Floor(float left,float right,float y=FloorY)
    {
        float width=right-left, center=(right+left)*.5f;
        Box("Walkway",scenery,new Vector3(center,y-.52f,0),new Vector3(width,1.04f,3.5f),hull,true);
        Strip("Deck edge",scenery,new Vector3(center,y-.10f,-1.77f),new Vector3(width,.13f,.12f),trim);
        Strip("Deck signal",scenery,new Vector3(center,y-.30f,-1.79f),new Vector3(width,.045f,.075f),glow);
        for(float x=left+.6f;x<right-.4f;x+=3.5f)
            Box("Deck rib",scenery,new Vector3(x,y-.68f,-1.79f),new Vector3(.13f,.55f,.11f),trim);
    }
    private void Platform(float x,float y,float w)
    {
        Box("Upper deck",scenery,new Vector3(x,y-.19f,0),new Vector3(w,.38f,2.6f),hull,true);
        Strip("Platform edge",scenery,new Vector3(x,y-.11f,-1.34f),new Vector3(w,.07f,.12f),glow);
        for (float k=-w/2+.4f;k<w/2;k+=1.7f)
            Box("Bracket",scenery,new Vector3(x+k,y-.55f,1.0f),new Vector3(.14f,.6f,.20f),trim);
    }
    private void Obstacle(float x,float y,float w,float h)
    {
        Box("Machine housing",scenery,new Vector3(x,y+h*.5f,0),new Vector3(w,h,2.5f),hull,true);
        Box("Panel",scenery,new Vector3(x,y+h*.5f,-1.29f),new Vector3(w*.77f,h*.66f,.07f),trim);
        Strip("Indicator",scenery,new Vector3(x,y+h*.68f,-1.34f),new Vector3(w*.63f,.07f,.04f),glow);
    }

    private void Decor(GameObject prefab, Vector3 p, Vector3 desiredSize, float yaw=0)
    {
        if (prefab == null) return;
        var go=Instantiate(prefab,scenery,false);
        go.transform.localPosition=Vector3.zero;
        go.transform.localRotation=Quaternion.Euler(0,yaw,0);
        go.transform.localScale=Vector3.one;
        foreach(var col in go.GetComponentsInChildren<Collider>(true)) col.enabled=false;
        foreach(var l in go.GetComponentsInChildren<Light>(true)) l.enabled=false;
        var rs=go.GetComponentsInChildren<Renderer>(true);
        if (rs.Length==0) { Destroy(go); return; }
        Bounds bounds=rs[0].bounds;
        foreach(var r in rs) { bounds.Encapsulate(r.bounds); r.shadowCastingMode=ShadowCastingMode.Off; r.receiveShadows=false; }
        float scale=Mathf.Min(desiredSize.x/Mathf.Max(.05f,bounds.size.x),desiredSize.y/Mathf.Max(.05f,bounds.size.y),desiredSize.z/Mathf.Max(.05f,bounds.size.z));
        var pivot=bounds.center-go.transform.position;
        go.transform.localScale=Vector3.one*scale;
        go.transform.localPosition=p-pivot*scale;
    }

    private void Backdrop()
    {
        Box("Deep station wall",scenery,new Vector3(length*.5f,4.1f,6.2f),new Vector3(length+12,15,.7f),back);
        for(float x=-2;x<length+4;x+=7f)
        {
            Box("Structural column",scenery,new Vector3(x,4.3f,4.7f),new Vector3(.48f,11,1.3f),hull);
            Box("Column brace",scenery,new Vector3(x,6.15f,3.95f),new Vector3(.7f,.32f,.35f),trim);
            Strip("Room light",scenery,new Vector3(x+.55f,5.8f,4.06f),new Vector3(.1f,2.0f,.06f),glow);
            Box("Recess panel",scenery,new Vector3(x+3.4f,3.1f,5.52f),new Vector3(5.8f,5.6f,.15f),hull);
            if(art!=null) Decor(((Mathf.RoundToInt(x)+sector)%3==0)?art.fan:art.wall,new Vector3(x+3.3f,3.35f,5.1f),new Vector3(5.75f,6.0f,1.2f),90);
            Strip("Service rail",scenery,new Vector3(x+3.4f,7.25f,4.6f),new Vector3(6.3f,.10f,.25f),trim);
        }
        for(float x=8;x<length-3;x+=13)
        {
            if (art!=null) Decor((sector==1)?art.bentPipes:art.pipes,new Vector3(x,1.9f,3.65f),new Vector3(4,3.6f,1),90);
            if (art!=null) Decor((sector==2)?art.securityCam:art.wallLight,new Vector3(x+3,5.1f,3.8f),new Vector3(1.7f,1.3f,1.0f),90);
        }
        Box("Ceiling boundary",scenery,new Vector3(length*.5f,8.65f,0),new Vector3(length+8,1,3.6f),hull,true);
        Box("Entrance bulkhead",scenery,new Vector3(-2,3,0),new Vector3(.8f,9,3.6f),hull,true);
        Box("End bulkhead",scenery,new Vector3(length+1,3,0),new Vector3(.8f,9,3.6f),hull,true);
        Strip("Overhead rail",scenery,new Vector3(length*.5f,7.94f,-1.85f),new Vector3(length+4,.1f,.12f),glow);
        if(art!=null)
        {
            Decor(art.crate,new Vector3(4,0.85f,2.3f),new Vector3(1.4f,1.5f,1.1f),15);
            Decor(art.barrel,new Vector3(length-9,0.7f,2.15f),new Vector3(1,1.4f,1),0);
        }
    }

    private void PulseField(float left,float right,float y,bool timed=false)
    {
        float w=right-left;
        var v=Box(timed?"Surge field":"Coolant channel",map,new Vector3((left+right)*.5f,y,0),new Vector3(w,.17f,3.6f),timed?orange:cold);
        hazards.Add(new Hazard { visual=v,bounds=new Bounds(v.position+Vector3.up*.18f,new Vector3(w,.65f,3)),phase=hazards.Count*.87f,timed=timed });
        for(float x=left+.25f;x<right;x+=.7f)
            Strip("Warning mark",scenery,new Vector3(x,y+.08f,-1.82f),new Vector3(.27f,.055f,.07f),orange);
    }

    private void MovingDeck(float x,float y,float w,float amplitude,float phase)
    {
        var deck=Empty("Actuated platform",map,new Vector3(x,y,0));
        Box("Moving deck",deck,new Vector3(0,-.2f,0),new Vector3(w,.4f,2.8f),hull,true);
        Strip("Moving edge",deck,new Vector3(0,-.1f,-1.46f),new Vector3(w,.08f,.12f),glow);
        lifts.Add(new Lift { body=deck,home=deck.position,amplitude=amplitude,phase=phase,previous=deck.position });
    }

    private void PowerCell(float x,float y)
    {
        var t=Empty("Power cell",map,new Vector3(x,y,0));
        var gem=Box("Crystal core",t,Vector3.zero,new Vector3(.45f,.55f,.45f),glow);
        gem.localRotation=Quaternion.Euler(35,35,45);
        Shape("Cell upper",t,PrimitiveType.Cylinder,new Vector3(0,.37f,0),new Vector3(.62f,.06f,.62f),trim);
        Shape("Cell lower",t,PrimitiveType.Cylinder,new Vector3(0,-.37f,0),new Vector3(.62f,.06f,.62f),trim);
        cells.Add(new Cell {body=t,home=t.position});
    }

    private void SpawnDrone(float x,float y,int kind,float range=0)
    {
        // 0: ground walker, 1: hovering scout, 2: sentry cannon, 3: Core Warden
        var root=Empty(kind==3?"Core Warden":kind==1?"Survey drone":kind==2?"Pulse sentry":"Crawler",map,new Vector3(x,y,0));
        float s=kind==3?2.15f:1f;
        var casing=Shape("Armoured shell",root,kind==0?PrimitiveType.Cube:PrimitiveType.Sphere,Vector3.zero,new Vector3(1.21f*s,.85f*s,.95f*s),enemyShell);
        if(kind==0) casing.localRotation=Quaternion.Euler(0,0,7);
        Shape("Central core",root,PrimitiveType.Sphere,new Vector3(0,.02f,-.53f*s),new Vector3(.55f*s,.50f*s,.20f*s),enemyEye);
        var eye=Empty("Core lamp",root,new Vector3(0,.05f,-.71f*s));
        Box("Visor",eye,Vector3.zero,new Vector3(.35f*s,.12f*s,.07f),white);
        for(int side=-1;side<=1;side+=2)
        {
            Box("Armour shoulder",root,new Vector3(side*.65f*s,.13f*s,0),new Vector3(.28f*s,.43f*s,.85f*s),trim);
            if(kind==0 || kind==3)
            {
                Shape("Locomotor",root,PrimitiveType.Cylinder,new Vector3(side*.44f*s,-.39f*s,-.03f),new Vector3(.34f*s,.24f*s,.34f*s),trim).localRotation=Quaternion.Euler(90,0,0);
                Box("Foot",root,new Vector3(side*.44f*s,-.55f*s,0),new Vector3(.48f*s,.15f*s,.7f*s),enemyShell);
            } else {
                Shape("Emitter wing",root,PrimitiveType.Cylinder,new Vector3(side*.66f*s,-.17f*s,0),new Vector3(.5f*s,.22f*s,.5f*s),trim);
                Strip("Thruster",root,new Vector3(side*.66f*s,-.37f*s,0),new Vector3(.25f*s,.15f*s,.25f*s),orange);
            }
        }
        if(kind==2 || kind==3) Box("Pulse barrel",root,new Vector3(0,.34f*s,-.1f),new Vector3(1.45f*s,.21f*s,.35f*s),trim);
        int health=kind==3?28:kind==2?4:kind==1?3:2;
        drones.Add(new Drone {body=root,eye=eye,home=root.position,range=range,speed=kind==0?1.25f:kind==3?.62f:1.1f,phase=drones.Count*.85f,shotAt=Time.time+1.8f,kind=kind,hp=health,maxHp=health});
    }

    private void SetCheckpoint(float x,float y)
    {
        checkpoint=Empty("Repair beacon",map,new Vector3(x,y,0));
        Box("Beacon plinth",checkpoint,new Vector3(0,.16f,0),new Vector3(.92f,.32f,1.3f),trim);
        Box("Service beacon",checkpoint,new Vector3(0,.80f,.5f),new Vector3(.35f,1.3f,.32f),hull);
        checkpointLamp=Shape("Beacon light",checkpoint,PrimitiveType.Sphere,new Vector3(0,1.52f,.5f),new Vector3(.42f,.42f,.42f),glow);
        Strip("Beacon signal",checkpoint,new Vector3(0,.35f,-.66f),new Vector3(.8f,.09f,.07f),glow);
    }
    private void MakeGate(float x)
    {
        var frame=Empty("Exit airlock",map,new Vector3(x,0,0));
        Box("Door frame left",frame,new Vector3(-.78f,1.7f,0),new Vector3(.25f,3.4f,3.1f),trim);
        Box("Door frame right",frame,new Vector3(.78f,1.7f,0),new Vector3(.25f,3.4f,3.1f),trim);
        Box("Door header",frame,new Vector3(0,3.34f,0),new Vector3(1.75f,.27f,3.1f),hull);
        gate=Box("Locked airlock",frame,new Vector3(0,1.61f,0),new Vector3(.6f,3.2f,3.1f),enemyShell,true);
        Strip("Lock indication",frame,new Vector3(0,2.95f,-1.59f),new Vector3(.4f,.22f,.08f),orange);
        gate.gameObject.layer=Ground;
    }

    private void LoadSector(int index)
    {
        shifting=true; sector=index;
        if(map!=null) { map.gameObject.SetActive(false); Destroy(map.gameObject); }
        foreach(var m in mats) if(m!=null) Destroy(m);
        mats.Clear(); drones.Clear(); cells.Clear(); hazards.Clear(); lifts.Clear(); bolts.Clear();
        hp=MaxHealth; foundCells=0; enemiesLeft=0; checkpointSaved=false; gateOpen=false; complete=false;
        map=Empty("Sector "+(index+1),transform,Vector3.zero);
        scenery=Empty("Station architecture",map,Vector3.zero);
        CreatePalette();
        length=index==0?67:index==1?81:index==2?88:65;
        Backdrop();
        if(index==0)
        {
            Floor(-2,22); Floor(25.3f,45); Floor(48.5f,length+1);
            Platform(17,2.0f,4.8f); Platform(34,2.1f,6); Platform(40.5f,4.25f,4.6f);
            PulseField(22,25.3f,-1); PulseField(45,48.5f,-1);
            Obstacle(11,0,1.4f,1); Obstacle(54,0,2,1.25f);
            PowerCell(17,2.78f); PowerCell(40.5f,5.02f); PowerCell(59,.8f);
            SpawnDrone(29,.62f,0,2.5f); SpawnDrone(39,2.0f,1,2.3f); SpawnDrone(58,.65f,2);
            SetCheckpoint(31,0);
        }
        else if(index==1)
        {
            Floor(-2,15); Floor(19,33); Floor(37,52); Floor(58,67); Floor(71,length+1);
            Platform(25,2.2f,5f); Platform(43,2.7f,4.2f); Platform(62.2f,2.3f,4);
            MovingDeck(55,1.05f,2.5f,.84f,.1f);
            PulseField(15,19,-.8f); PulseField(33,37,-.8f); PulseField(52,58,-.75f); PulseField(67,71,-.8f);
            PulseField(27,30,.12f,true); PulseField(74,77,.12f,true);
            Obstacle(10,0,1.7f,1.2f); Obstacle(47,0,2,1.1f);
            PowerCell(25,2.95f); PowerCell(43,3.45f); PowerCell(62.2f,3.1f);
            SpawnDrone(21,.64f,0,1.5f); SpawnDrone(40,1.8f,1,2.0f); SpawnDrone(49,.7f,2); SpawnDrone(78,.65f,0,1.2f);
            SetCheckpoint(47-3,0);
        }
        else if(index==2)
        {
            Floor(-2,23); Floor(27,49); Floor(53,length+1);
            Platform(9,1.7f,4.6f); Platform(15,3.7f,4.4f); Platform(21,5.6f,5.2f);
            Platform(32,2.2f,5.2f); Platform(38,4.2f,5.5f); MovingDeck(46,3,3,1.35f,1.1f);
            Platform(57,2.1f,5); Platform(63,4.1f,5); Platform(71,2.5f,5);
            PulseField(23,27,-.8f); PulseField(49,53,-.8f); PulseField(75,78,.1f,true);
            Obstacle(30,0,1.0f,1.1f); Obstacle(82,0,1.8f,1.2f);
            PowerCell(21,6.38f); PowerCell(38,4.98f); PowerCell(63,4.88f);
            SpawnDrone(12,2.9f,1,2.2f); SpawnDrone(34,.65f,0,2); SpawnDrone(45,2.2f,1,2.4f);
            SpawnDrone(62,.7f,2); SpawnDrone(80,.65f,0,1.3f);
            SetCheckpoint(55,0);
        }
        else
        {
            Floor(-2,21); Floor(25,length+1);
            Platform(13,2.1f,5); Platform(33,2.3f,5); Platform(45,2.1f,5); Platform(54,4.15f,5);
            PulseField(21,25,-.85f); PulseField(26,29,.12f,true);
            PowerCell(13,2.85f);
            SpawnDrone(18,.65f,0,1.8f); SpawnDrone(36,1.9f,1,2.0f); SpawnDrone(47,1.35f,3,5.5f);
            SetCheckpoint(31,0);
        }
        totalCells=cells.Count; enemiesLeft=drones.Count;
        MakeGate(length-2);
        spawn=new Vector3(2,.06f,0); respawn=spawn;
        ResetPlayer(spawn);
        previousPlayer=player.transform.position;
        sectorStarted=Time.time; nextShot=0; invulnerableUntil=Time.time+1.2f;
        snapCamera=true; shifting=false;
        PlayerPrefs.SetInt("VelocityCore.CampaignSector",index); PlayerPrefs.Save();
        ShowNotice(Titles[sector],3.8f);
        UpdateHud(true);
    }

    private void ResetPlayer(Vector3 pos)
    {
        booster.ResetForCampaign();
        player.ResetForCampaign(pos);
        previousPlayer=pos;
    }

    private void Fire(Vector3 origin,Vector3 direction,bool hostile,float speed)
    {
        Bolt b=null;
        foreach(var item in bolts) if(item.ttl<=0) { b=item; break; }
        if(b==null && bolts.Count<40)
        {
            b=new Bolt();
            b.body=Shape("Pulse projectile",map,PrimitiveType.Sphere,origin,new Vector3(.34f,.18f,.18f),hostile?enemyEye:glow);
            bolts.Add(b);
        }
        if(b==null) return;
        b.body.GetComponent<Renderer>().sharedMaterial=hostile?enemyEye:glow;
        b.body.position=origin; b.velocity=direction.normalized*speed; b.ttl=2.6f; b.hostile=hostile;
        b.body.rotation=Quaternion.FromToRotation(Vector3.right,direction.normalized);
        b.body.gameObject.SetActive(true);
    }
    private void StopBolt(Bolt b) { b.ttl=0; b.body.gameObject.SetActive(false); }
    private static float SegmentDistance(Vector3 a,Vector3 b,Vector3 p)
    {
        Vector3 v=b-a; float t=Mathf.Clamp01(Vector3.Dot(p-a,v)/Mathf.Max(.0001f,v.sqrMagnitude));
        return Vector3.Distance(a+v*t,p);
    }
    private void HitDrone(Drone drone,int damage)
    {
        if(drone.defeated || Time.time<drone.hurtUntil) return;
        drone.hp-=damage; drone.hurtUntil=Time.time+.12f;
        if(drone.hp<=0)
        {
            drone.defeated=true; enemiesLeft--; drone.body.gameObject.SetActive(false);
            ShowNotice(drone.kind==3?"WARDEN DISABLED":"SENTRY DISABLED",1.2f);
        } else drone.eye.localScale=Vector3.one*1.4f;
    }
    private void Hurt(int count)
    {
        if(Time.time<invulnerableUntil || complete) return;
        hp=Mathf.Max(0,hp-count); invulnerableUntil=Time.time+1.1f;
        if(hp==0) Respawn(); else ShowNotice("HULL DAMAGED",.8f);
    }
    private void Respawn()
    {
        hp=MaxHealth;
        foreach(var b in bolts) StopBolt(b);
        ResetPlayer(respawn);
        invulnerableUntil=Time.time+2f; snapCamera=true;
        ShowNotice(checkpointSaved?"REPAIR BEACON  /  RESTORED":"SECTOR ENTRY  /  RESTORED",2f);
    }

    private void Update()
    {
        if(!active || shifting || map==null || player==null) return;
        if(complete)
        {
            if(MobileControls.JumpPressed || (Keyboard.current!=null && Keyboard.current.enterKey.wasPressedThisFrame))
                LoadSector(0);
            return;
        }
        float now=Time.time, elapsed=now-sectorStarted;
        Vector3 p=player.transform.position;
        if(p.y< -2.2f || p.y>10f || p.x < -4 || p.x > length+4) { Respawn(); p=player.transform.position; }
        Vector3 chest=p+Vector3.up*.72f;
        bool shooting=MobileControls.FireHeld || (Keyboard.current!=null && Keyboard.current.fKey.isPressed) ||
            (Gamepad.current!=null && Gamepad.current.rightTrigger.isPressed);
        if(shooting && player.canMove && now>=nextShot)
        {
            float d=player.GetDirection()>0?1:-1;
            Vector3 aim=Vector3.right*d;
            float nearest=9f;
            foreach(var target in drones)
            {
                if(target.defeated) continue;
                Vector3 delta=target.body.position-chest;
                if(delta.x*d<.25f || Mathf.Abs(delta.y)>Mathf.Abs(delta.x)*.48f) continue;
                if(delta.magnitude<nearest) { nearest=delta.magnitude; aim=delta.normalized; }
            }
            Fire(chest+aim*.62f,aim,false,17f);
            nextShot=now+.22f;
        }
        foreach(var l in lifts)
        {
            var old=l.body.position; var dest=l.home+Vector3.up*Mathf.Sin(elapsed*1.4f+l.phase)*l.amplitude;
            l.body.position=dest;
            float half=l.body.GetChild(0).localScale.x*.5f;
            if(player.isGrounded && Mathf.Abs(p.x-old.x)<half+.1f && Mathf.Abs(p.y-old.y)<.32f)
                controller.Move(dest-old);
            l.previous=dest;
        }
        foreach(var h in hazards)
        {
            bool enabledField=!h.timed || Mathf.Repeat(elapsed+h.phase,3.2f)<1.55f;
            h.visual.gameObject.SetActive(enabledField);
            if(enabledField && h.bounds.Contains(p+Vector3.up*.1f)) Hurt(1);
        }
        foreach(var c in cells)
        {
            if(c.claimed) continue;
            c.body.position=c.home+Vector3.up*Mathf.Sin(elapsed*2.6f+c.home.x)*.12f;
            c.body.Rotate(0,70*Time.deltaTime,0);
            if(Vector3.Distance(c.body.position,chest)<1.05f)
            {
                c.claimed=true; foundCells++; c.body.gameObject.SetActive(false); ShowNotice("POWER CELL  "+foundCells+"/"+totalCells,1.7f);
            }
        }
        if(!checkpointSaved && checkpoint!=null && Mathf.Abs(p.x-checkpoint.position.x)<1.1f && Mathf.Abs(p.y-checkpoint.position.y)<1.2f)
        {
            checkpointSaved=true; hp=MaxHealth; respawn=checkpoint.position+Vector3.up*.06f;
            checkpointLamp.GetComponent<Renderer>().sharedMaterial=safeGlow;
            ShowNotice("REPAIR BEACON ACTIVE",2f);
        }
        foreach(var drone in drones)
        {
            if(drone.defeated) continue;
            Vector3 q=drone.home;
            q.x+=Mathf.Sin(elapsed*drone.speed+drone.phase)*drone.range;
            if(drone.kind==1) q.y+=Mathf.Sin(elapsed*1.9f+drone.phase)*.62f;
            if(drone.kind==3) q.y+=Mathf.Sin(elapsed*1.2f)*.12f;
            drone.body.position=q;
            if(now>=drone.hurtUntil) drone.eye.localScale=Vector3.one;
            float radius=drone.kind==3?1.55f:.82f;
            if(SegmentDistance(previousPlayer+Vector3.up*.72f,chest,q)<radius+.30f)
            {
                if(booster.isActive() || booster.activeShineSpark || player.isDashing) HitDrone(drone,drone.kind==3?3:5);
                else Hurt(1);
            }
            if(drone.defeated) continue;
            if(drone.kind!=0 && now>drone.shotAt && Mathf.Abs(p.x-q.x)<13f)
            {
                Vector3 dir=(chest-q).normalized;
                Fire(q+dir*.65f,dir,true,drone.kind==3?7.3f:5.5f);
                if(drone.kind==3 && drone.hp<=drone.maxHp/2)
                {
                    Fire(q,new Vector3(dir.x,dir.y+.35f,0),true,6.5f);
                    Fire(q,new Vector3(dir.x,dir.y-.35f,0),true,6.5f);
                }
                drone.shotAt=now+(drone.kind==3?(drone.hp<=drone.maxHp/2?1.15f:1.7f):2.3f);
            }
        }
        foreach(var b in bolts)
        {
            if(b.ttl<=0) continue;
            Vector3 a=b.body.position, end=a+b.velocity*Time.deltaTime;
            b.ttl-=Time.deltaTime;
            if(b.ttl<=0 || Physics.Linecast(a,end,1<<Ground,QueryTriggerInteraction.Ignore)) { StopBolt(b); continue; }
            if(b.hostile)
            {
                if(SegmentDistance(a,end,chest)<.62f) { StopBolt(b); Hurt(1); continue; }
            }
            else
            {
                bool hit=false;
                foreach(var drone in drones)
                {
                    if(drone.defeated) continue;
                    if(SegmentDistance(a,end,drone.body.position)<(drone.kind==3?1.3f:.68f))
                    { HitDrone(drone,1); hit=true; break; }
                }
                if(hit) { StopBolt(b); continue; }
            }
            b.body.position=end;
        }
        if(!gateOpen && foundCells==totalCells && enemiesLeft==0)
        {
            gateOpen=true; gate.gameObject.SetActive(false);
            ShowNotice("AIRLOCK UNLOCKED  /  PROCEED",3);
        }
        if(gateOpen && p.x>length-2 && p.y<3.2f)
        {
            if(sector+1<Titles.Length) { LoadSector(sector+1); return; }
            complete=true; PlayerPrefs.DeleteKey("VelocityCore.CampaignSector"); PlayerPrefs.Save();
            ShowNotice("STATION SECURED  /  PRESS JUMP TO REPLAY",9999);
            player.canMove=false;
        }
        previousPlayer=player.transform.position;
        UpdateHud(false);
    }

    private void LateUpdate()
    {
        if(!active || cam==null || player==null) return;
        Vector3 p=player.transform.position;
        float half=cam.orthographicSize*cam.aspect;
        float right=Mathf.Max(half,length-half);
        float x=Mathf.Clamp(p.x+1.5f,Mathf.Min(half,length*.5f),right);
        float y=Mathf.Clamp(p.y+1.35f,2.5f,5.1f);
        Vector3 target=new Vector3(x,y,-14.5f);
        cameraPosition=snapCamera?target:Vector3.Lerp(cameraPosition,target,1f-Mathf.Exp(-8f*Time.deltaTime));
        snapCamera=false;
        cam.transform.position=cameraPosition;
    }

    private RectTransform Panel(string name,Transform parent,Vector2 anchors,Vector2 pivot,Vector2 pos,Vector2 size,Color color)
    {
        var go=new GameObject(name,typeof(RectTransform),typeof(Image));
        var r=go.GetComponent<RectTransform>(); r.SetParent(parent,false);
        r.anchorMin=anchors; r.anchorMax=anchors; r.pivot=pivot; r.anchoredPosition=pos; r.sizeDelta=size;
        var image=go.GetComponent<Image>(); image.color=color; image.raycastTarget=false;
        return r;
    }
    private Text Label(string name,Vector2 anchor,Vector2 pivot,Vector2 pos,Vector2 size,int point,TextAnchor alignment,Color color)
    {
        var go=new GameObject(name,typeof(RectTransform),typeof(Text));
        var r=go.GetComponent<RectTransform>(); r.SetParent(hudRoot,false);
        r.anchorMin=anchor; r.anchorMax=anchor; r.pivot=pivot; r.anchoredPosition=pos; r.sizeDelta=size;
        var t=go.GetComponent<Text>(); t.font=font; t.fontSize=point; t.alignment=alignment; t.color=color; t.raycastTarget=false;
        t.horizontalOverflow=HorizontalWrapMode.Wrap; t.verticalOverflow=VerticalWrapMode.Truncate;
        return t;
    }
    private void BuildHud()
    {
        var go=new GameObject("Velocity HUD",typeof(RectTransform),typeof(Canvas),typeof(CanvasScaler));
        go.transform.SetParent(transform,false); canvas=go.GetComponent<Canvas>();
        canvas.renderMode=RenderMode.ScreenSpaceOverlay; canvas.sortingOrder=120;
        var scaler=go.GetComponent<CanvasScaler>(); scaler.uiScaleMode=CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution=new Vector2(1280,720); scaler.matchWidthOrHeight=1;
        hudRoot=go.GetComponent<RectTransform>(); font=Resources.GetBuiltinResource<Font>("Arial.ttf");
        var top=new Vector2(0,1); var centerTop=new Vector2(.5f,1);
        Panel("Status plate",hudRoot,top,top,new Vector2(20,-16),new Vector2(450,104),new Color(.017f,.032f,.055f,.83f));
        title=Label("Sector title",top,top,new Vector2(34,-23),new Vector2(420,29),21,TextAnchor.MiddleLeft,Color.white);
        Panel("Health background",hudRoot,top,top,new Vector2(34,-61),new Vector2(231,12),new Color(.15f,.24f,.29f,.9f));
        healthFill=Panel("Hull health",hudRoot,top,top,new Vector2(34,-61),new Vector2(231,12),new Color(.22f,.95f,.58f,1));
        status=Label("Objective",top,top,new Vector2(34,-79),new Vector2(430,28),15,TextAnchor.MiddleLeft,new Color(.76f,.88f,.94f));
        Panel("Progress back",hudRoot,new Vector2(1,1),new Vector2(1,1),new Vector2(-24,-22),new Vector2(205,6),new Color(.2f,.26f,.32f,.7f));
        progressFill=Panel("Progress",hudRoot,new Vector2(1,1),new Vector2(1,1),new Vector2(-24,-22),new Vector2(205,6),new Color(.22f,.86f,1f));
        tip=Label("Mission hint",centerTop,new Vector2(.5f,1),new Vector2(0,-130),new Vector2(680,42),18,TextAnchor.UpperCenter,new Color(.77f,.86f,.95f));
        notice=Label("Message",new Vector2(.5f,.5f),new Vector2(.5f,.5f),new Vector2(0,132),new Vector2(840,70),30,TextAnchor.MiddleCenter,Color.white);
        bossText=Label("Boss status",centerTop,new Vector2(.5f,1),new Vector2(0,-88),new Vector2(500,35),18,TextAnchor.MiddleCenter,new Color(1,.38f,.34f));
    }
    private void ShowNotice(string message,float seconds)
    {
        if(notice==null) return;
        notice.text=message;
        noticeUntil=Time.time+seconds;
    }
    private void UpdateHud(bool force)
    {
        if(!force && Time.time<lastHudAt+.12f) return;
        lastHudAt=Time.time;
        title.text=Titles[sector];
        healthFill.sizeDelta=new Vector2(231f*hp/MaxHealth,12);
        string ability=booster.isActive()?"BOOST":booster.isEnergyStored()?"CHARGED":"READY";
        status.text="HULL "+hp+"/"+MaxHealth+"   |   CELLS "+foundCells+"/"+totalCells+"   |   HOSTILES "+enemiesLeft+"   |   "+ability;
        progressFill.sizeDelta=new Vector2(205*Mathf.Clamp01(player.transform.position.x/length),6);
        tip.text=Time.time-sectorStarted<7?Hints[sector]:(gateOpen?"AIRLOCK OPEN  /  GO RIGHT":"");
        if(Time.time>noticeUntil) notice.text="";
        bossText.text="";
        foreach(var d in drones) if(d.kind==3 && !d.defeated && Mathf.Abs(player.transform.position.x-d.body.position.x)<15)
            bossText.text="CORE WARDEN   "+d.hp+" / "+d.maxHp;
    }
    private void OnDestroy() { foreach(var m in mats) if(m!=null) Destroy(m); }
}
