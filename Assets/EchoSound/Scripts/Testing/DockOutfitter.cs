using EchoSound.Combat;
using UnityEngine;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace EchoSound.Testing
{
    /// <summary>Permanent purchases use banked credits. Sampling a dye only touches the fitting model.</summary>
    internal sealed class DockOutfitter
    {
        private const string UniformKey = "EchoSound_Uniform";
        private const string Hydrophone = "hydrophone", Pouch = "pouch", Cell = "cell";
        private const string Pack = "salvage-pack", Vision = "night-vision", Tablet = "camera-tablet", Radio = "radio";
        private static readonly (string id, int price)[] Supplies =
            { (Pouch, 60), (Hydrophone, 90), (Cell, 120), (Pack, 150), (Vision, 200), (Tablet, 260), (Radio, 80) };
        private static readonly (string name, Color32 cloth, Color32 tape, int price)[] Suits =
        {
            ("Pelagic", new(43,82,88,255), new(255,143,28,255), 0),
            ("Rescue", new(222,88,32,255), new(255,232,161,255), 0),
            ("Lagoon", new(27,156,157,255), new(152,255,215,255), 0),
            ("Cobalt", new(59,94,189,255), new(159,222,255,255), 0),
            ("Beacon", new(227,164,45,255), new(255,242,179,255), 45),
            ("Crimson", new(184,43,60,255), new(255,169,116,255), 45),
            ("Kelp", new(92,138,63,255), new(216,255,162,255), 60),
            ("Iris", new(129,79,172,255), new(241,195,255,255), 60),
            ("Glacier", new(200,218,218,255), new(66,201,255,255), 90),
            ("Trench", new(28,35,51,255), new(255,69,62,255), 90)
        };

        private readonly VisualElement root;
        private readonly ExplorerAvatar owner;
        private readonly Button apply;
        private readonly Button[] swatches = new Button[Suits.Length];
        private readonly Transform deck;
        private ExplorerAvatar model;
        private Camera portrait;
        private RenderTexture texture;
        private int selected, equipped;

        public DockOutfitter(VisualElement root, ExplorerAvatar owner, Transform deck)
        {
            this.root = root;
            this.owner = owner;
            this.deck = deck;
            foreach (var (id, price) in Supplies)
            {
                root.Q<Button>("buy-" + id).clicked += () =>
                {
                    if (SalvageAccount.TryBuy(id, price)) RefreshBank();
                };
            }
            string saved = PlayerPrefs.GetString(UniformKey);
            equipped = System.Array.FindIndex(Suits, suit => suit.name == saved);
            if (equipped < 0 || !Owned(equipped)) equipped = 0;
            Dress(owner, equipped);
            var palette = root.Q("palette");
            for (int i = 0; i < Suits.Length; i++)
            {
                int index = i;
                var chip = new Button(() => Select(index)) { name = "swatch-" + i, tooltip = Suits[i].name };
                chip.AddToClassList("swatch");
                var fabric = new VisualElement { pickingMode = PickingMode.Ignore };
                fabric.style.backgroundColor = (Color)Suits[i].cloth;
                chip.Add(fabric);
                palette.Add(chip);
                swatches[i] = chip;
            }
            var trace = root.Q("echo-trace");
            for (int i = 0; i < 36; i++)
            {
                float peak = Mathf.Exp(-Mathf.Abs(i - 10) * .19f);
                float ripple = Mathf.Abs(Mathf.Cos((i - 10) * .81f));
                var bar = new VisualElement();
                bar.style.height = 2 + peak * (6 + 16 * ripple);
                trace.Add(bar);
            }
            apply = root.Q<Button>("apply-suit");
            apply.clicked += Equip;
            root.Q<Button>("turn-suit").clicked += () => model.transform.Rotate(0, 90, 0);
            RefreshBank();
        }

        public static float BeaconRange => SalvageAccount.Owns(Hydrophone) ? 20f : 12f;
        public static bool HasPack => SalvageAccount.Owns(Pack);

        // A departure creates one player for the entire dive, including manual layout changes.
        public static void Prepare(FirstPersonPlayer diver)
        {
            if (SalvageAccount.Owns(Pouch)) diver.GetComponent<PlayerDecoyThrower>().AddPouch();
            if (SalvageAccount.Owns(Cell))
            {
                var stamina = diver.GetComponent<StaminaComponent>();
                stamina.maxStamina += 25f;
                stamina.currentStamina += 25f;
            }
            if (SalvageAccount.Owns(Vision))
            {
                if (!diver.TryGetComponent<NightVision>(out var vision)) vision = diver.gameObject.AddComponent<NightVision>();
                vision.Set(false);
            }
            if (SalvageAccount.Owns(Tablet))
            {
                if (!diver.TryGetComponent<CameraTablet>(out var tablet)) tablet = diver.gameObject.AddComponent<CameraTablet>();
                tablet.Lower();
            }
            if (SalvageAccount.Owns(Radio))
            {
                if (!diver.TryGetComponent<CrewRadio>(out var radio)) radio = diver.gameObject.AddComponent<CrewRadio>();
                radio.Set(false);
            }
        }

        private void RefreshBank()
        {
            int balance = SalvageAccount.Balance;
            string credits = $"{balance:N0} cr";
            foreach (var name in new[] { "dock-bank", "shop-bank", "crew-bank" })
                root.Q<Label>(name).text = credits;
            foreach (var (id, price) in Supplies)
            {
                var button = root.Q<Button>("buy-" + id);
                bool owned = SalvageAccount.Owns(id);
                button.text = owned ? "Installed" : balance >= price ? $"Buy   {price} cr" : $"{price} cr";
                button.EnableInClassList("owned", owned);
                button.SetEnabled(!owned && balance >= price);
            }
        }

        private static bool Owned(int i) => Suits[i].price == 0 || SalvageAccount.Owns("dye-" + Suits[i].name);

        private static void Dress(ExplorerAvatar avatar, int i) => avatar.SetUniform(Suits[i].cloth, Suits[i].tape);

        private void Select(int i)
        {
            selected = i;
            Dress(model, i);
            foreach (var bar in root.Q("echo-trace").Children()) bar.style.backgroundColor = model.EchoColor;
            for (int j = 0; j < swatches.Length; j++) swatches[j].EnableInClassList("chosen", i == j);
            var suit = Suits[i];
            root.Q<Label>("dye-name").text = suit.name;
            bool owned = Owned(i);
            bool affordable = SalvageAccount.Balance >= suit.price;
            apply.text = i == equipped ? "Equipped" : owned ? "Equip" : affordable ?
                $"Buy & equip   {suit.price} cr" : $"Need {suit.price - SalvageAccount.Balance} more cr";
            apply.SetEnabled(i != equipped && (owned || affordable));
            root.Q<Label>("dye-price").text = owned ? "OWNED" : $"{suit.price} cr";
        }

        private void Equip()
        {
            var suit = Suits[selected];
            if (!Owned(selected) && !SalvageAccount.TryBuy("dye-" + suit.name, suit.price)) return;
            equipped = selected;
            Dress(owner, equipped);
            PlayerPrefs.SetString(UniformKey, suit.name);
            PlayerPrefs.Save();
            RefreshBank();
            Select(equipped);
        }

        public void Fitting(bool visible)
        {
            if (visible && !model)
            {
                // A separate rig keeps the full helmet visible, without moving the gameplay camera.
                model = Object.Instantiate(owner, deck);
                model.ownerCamera = null;
                model.transform.localPosition = Vector3.up * 36;
                model.ResetMotion();
                texture = new RenderTexture(560, 840, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
                portrait = new GameObject("Suit preview").AddComponent<Camera>();
                portrait.transform.SetParent(deck, false);
                portrait.transform.localPosition = new Vector3(0, 36.97f, -3.2f);
                portrait.fieldOfView = 36;
                portrait.farClipPlane = 5;
                portrait.clearFlags = CameraClearFlags.SolidColor;
                portrait.backgroundColor = new Color(.038f, .103f, .118f, 1);
                portrait.targetTexture = texture;
                root.Q("portrait").style.backgroundImage = Background.FromRenderTexture(texture);
            }
            if (!model) return;
            model.gameObject.SetActive(visible);
            portrait.enabled = visible;
            if (visible)
            {
                model.transform.localRotation = Quaternion.Euler(0, 157f, 0);
                Select(equipped);
                swatches[equipped].Focus();
            }
        }

        public void Dispose()
        {
            if (portrait) portrait.targetTexture = null;
            if (texture) Object.Destroy(texture);
        }
    }
}
