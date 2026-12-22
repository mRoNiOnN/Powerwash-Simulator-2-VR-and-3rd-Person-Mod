using Il2CppFuturLab.PW2;
using MelonLoader;
using UnityEngine;

namespace PowerWashVR.Game;

// Third person for flat-screen play.
//
// The game's camera stays in your head for everything the game does (aim,
// spray, interaction, walking). It is moved behind your shoulder only while it
// draws and put back straight after, together with the visibility of the two
// bodies: your third-person model is shown, the first-person arms and washer
// are not.
internal sealed class ThirdPerson
{
    private static ThirdPerson? instance;

    private readonly MelonLogger.Instance log;
    private readonly Settings settings;
    private PlayerRig? rig;
    private GameState? state;
    private bool active, applied;
    private float aimDistance = 8f;
    private float nextScan;
    private int lastHierarchy = -1;
    private int errors;

    // Found on a timer: what to hide and what to show.
    private readonly List<Renderer> firstPerson = new();
    private readonly List<Renderer> thirdPerson = new();

    // What was changed for the frame being drawn, to be put back.
    private Transform? moved;
    private Vector3 homePosition;
    private Quaternion homeRotation;
    private readonly List<(Transform Node, Vector3 LocalPosition, Quaternion LocalRotation, Vector3 Position, Quaternion Rotation)> children = new();
    private readonly List<(Renderer Renderer, bool Off)> hiddenNow = new();
    private readonly List<(Renderer Renderer, bool Off, UnityEngine.Rendering.ShadowCastingMode Shadows, int Layer)> shownNow = new();

    internal ThirdPerson(MelonLogger.Instance log, Settings settings)
    {
        this.log = log;
        this.settings = settings;
        instance = this;
    }

    internal void Update(bool vrRunning)
    {
        // Normally already done after the draw; never let a move add up.
        Restore();
        active = false;
        if (vrRunning || !settings.ThirdPerson)
            return;

        try
        {
            rig ??= new PlayerRig(log);
            state ??= new GameState(log);
            rig.Resolve();
            state.Update(rig);

            var character = state.Character;
            if (character is null || !rig.IsPlayer || !Allowed(state.StateName))
                return;
            // The game's own third-person moments are left to the game.
            if (character.CameraMode == PlayerCameraMode.ThirdPerson)
                return;

            Scan(character);
            active = thirdPerson.Count > 0;
        }
        catch (Exception exception)
        {
            Report(exception);
        }
    }

    // Screens with a camera or a view of their own.
    private static bool Allowed(string name) =>
        !name.Contains("JobComplete", StringComparison.Ordinal) && !name.Contains("Cutscene", StringComparison.Ordinal)
        && !name.Contains("Customisation", StringComparison.Ordinal) && !name.Contains("Photo", StringComparison.Ordinal);

    private void Scan(PlayerCharacter character)
    {
        var first = character.FirstPersonVisuals;
        var third = character.ThirdPersonVisuals;
        var firstRoot = first is not null && first != null ? first.transform : null;
        var thirdRoot = third is not null && third != null ? third.transform : null;
        var anchor = PlayerRig.Alive(rig!.Anchor) ? rig.Anchor : null;
        var arms = PlayerRig.Alive(rig.ArmsPivot) ? rig.ArmsPivot : null;

        // A washer or nozzle swap changes the size: looked at again at once.
        var size = 0;
        if (firstRoot is not null)
            size += firstRoot.hierarchyCount * 7919;
        if (thirdRoot is not null)
            size += thirdRoot.hierarchyCount;
        if (anchor is not null)
            size += anchor.hierarchyCount * 31;
        if (size == lastHierarchy && Time.unscaledTime < nextScan)
            return;
        lastHierarchy = size;
        nextScan = Time.unscaledTime + 1f;

        firstPerson.Clear();
        thirdPerson.Clear();
        CollectFirstPerson(firstRoot);
        CollectFirstPerson(anchor);
        CollectFirstPerson(arms);
        if (thirdRoot is not null)
            Meshes(thirdRoot, thirdPerson);
    }

    // Meshes only: the spray and splash particles stay.
    private static void Meshes(Transform root, List<Renderer> into)
    {
        var all = root.GetComponentsInChildren<Renderer>(true);
        for (var index = 0; all is not null && index < all.Length; index++)
        {
            var renderer = all[index];
            if (renderer is null || renderer == null)
                continue;
            if (renderer.TryCast<SkinnedMeshRenderer>() is null && renderer.TryCast<MeshRenderer>() is null)
                continue;
            into.Add(renderer);
        }
    }

    // As above, but what hangs under a nozzle anchor stays too (the jet's
    // effects live there), except the washer's own parts.
    private void CollectFirstPerson(Transform? root)
    {
        if (root is null)
            return;

        var gun = new HashSet<int>();
        var assembler = root.GetComponentInChildren<PowerWasherAssembler>(true);
        if (assembler is not null && assembler != null)
        {
            Add(gun, assembler.m_pressureGunRenderer);
            Add(gun, assembler.m_extensionRenderer);
            var nozzles = assembler.m_nozzleRenderers;
            for (var index = 0; nozzles is not null && index < nozzles.Count; index++)
                Add(gun, nozzles[index]);
        }

        var found = new List<Renderer>();
        Meshes(root, found);
        foreach (var renderer in found)
        {
            if (gun.Contains(renderer.GetInstanceID()) || !WasherFixes.UnderNozzle(renderer.transform, root))
                firstPerson.Add(renderer);
        }
    }

    private static void Add(HashSet<int> set, Renderer? renderer)
    {
        if (renderer is not null && renderer != null)
            set.Add(renderer.GetInstanceID());
    }

    // Called around the player camera's render (Patches).
    internal static void PreRender(PlayerCameraController controller)
    {
        var self = instance;
        if (self is null || !self.active || Patches.VrActive || !self.IsOwn(controller))
            return;
        try
        {
            self.Apply();
        }
        catch (Exception exception)
        {
            self.Restore();
            self.Report(exception);
        }
    }

    internal static void PostRender(PlayerCameraController controller)
    {
        var self = instance;
        if (self is not null && self.applied && self.IsOwn(controller))
            self.Restore();
    }

    private bool IsOwn(PlayerCameraController controller) =>
        rig?.Controller is { } own && controller is not null && own.Pointer == controller.Pointer;

    private void Apply()
    {
        Restore();
        var camera = rig!.Camera;
        var view = rig.CameraTransform;
        if (camera is null || view is null)
            return;

        var eye = view.position;
        var look = view.rotation;
        var player = view.root;

        // Behind the shoulder, pulled in if a wall is in the way.
        var offset = look * new Vector3(settings.ThirdPersonSide, settings.ThirdPersonHeight, -settings.ThirdPersonDistance);
        var length = offset.magnitude;
        var direction = offset / length;
        var free = Clear(eye, direction, length, player);
        if (free < length)
            free -= 0.2f;
        // No room behind: first person until there is.
        if (free < 0.5f)
            return;
        var position = eye + direction * free;

        // Turned to look at what your head looks at, so the centre of the
        // screen stays on the spot the washer is aimed at.
        var forward = look * Vector3.forward;
        var target = Mathf.Max(1.5f, 0.3f + Clear(eye + forward * 0.3f, forward, 30f, player));
        aimDistance = Mathf.Lerp(aimDistance, target, 1f - Mathf.Exp(-10f * Time.unscaledDeltaTime));
        var rotation = Quaternion.LookRotation(eye + forward * aimDistance - position, look * Vector3.up);

        applied = true;
        moved = view;
        view.GetLocalPositionAndRotation(out homePosition, out homeRotation);

        // The washer and arms hang off the camera: they stay where they were,
        // so the spray still starts in the right place.
        for (var index = 0; index < view.childCount; index++)
        {
            var child = view.GetChild(index);
            child.GetLocalPositionAndRotation(out var localPosition, out var localRotation);
            children.Add((child, localPosition, localRotation, child.position, child.rotation));
        }

        view.SetPositionAndRotation(position, rotation);
        foreach (var child in children)
            child.Node.SetPositionAndRotation(child.Position, child.Rotation);

        foreach (var renderer in firstPerson)
        {
            if (renderer is null || renderer == null)
                continue;
            hiddenNow.Add((renderer, renderer.forceRenderingOff));
            renderer.forceRenderingOff = true;
        }

        var mask = camera.cullingMask;
        foreach (var renderer in thirdPerson)
        {
            if (renderer is null || renderer == null)
                continue;
            var node = renderer.gameObject;
            shownNow.Add((renderer, renderer.forceRenderingOff, renderer.shadowCastingMode, node.layer));
            renderer.forceRenderingOff = false;
            if (renderer.shadowCastingMode == UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly)
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            if ((mask & (1 << node.layer)) == 0)
                node.layer = 0;
        }
    }

    // How far a ray goes before it meets something that is not the player.
    private static float Clear(Vector3 origin, Vector3 direction, float length, Transform player)
    {
        var travelled = 0f;
        for (var tries = 0; tries < 4 && travelled < length; tries++)
        {
            if (!Physics.Raycast(origin + direction * travelled, direction, out var hit, length - travelled, ~(1 << 2),
                    QueryTriggerInteraction.Ignore))
                return length;
            travelled += hit.distance;
            var met = hit.transform;
            if (met is null || met == null || !met.IsChildOf(player))
                return travelled;
            travelled += 0.05f;
        }

        return length;
    }

    private void Restore()
    {
        if (!applied)
            return;
        applied = false;

        if (moved is not null && moved != null)
            moved.SetLocalPositionAndRotation(homePosition, homeRotation);
        foreach (var child in children)
        {
            if (child.Node != null)
                child.Node.SetLocalPositionAndRotation(child.LocalPosition, child.LocalRotation);
        }

        foreach (var (renderer, off) in hiddenNow)
        {
            if (renderer != null)
                renderer.forceRenderingOff = off;
        }

        foreach (var (renderer, off, shadows, layer) in shownNow)
        {
            if (renderer == null)
                continue;
            renderer.forceRenderingOff = off;
            renderer.shadowCastingMode = shadows;
            renderer.gameObject.layer = layer;
        }

        children.Clear();
        hiddenNow.Clear();
        shownNow.Clear();
    }

    private void Report(Exception exception)
    {
        if (++errors <= 3)
            log.Error($"Third person (error #{errors}): {exception}");
    }
}
