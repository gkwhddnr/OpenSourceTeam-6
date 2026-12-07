using System;
using OpenSourceTeam6.Customers.Demo;
using OpenSourceTeam6.Customers.Unity;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;

namespace OpenSourceTeam6.Customers.Editor
{
    public static class EmployeeScenarioPreviewBuilder
    {
        private const string Project = "Assets/_Project/HaJongUk";
        public const string ScenePath = Project + "/Scenes/HJU_EmployeeScenario_Preview.unity";
        private const string Materials = Project + "/Scenes/HJU_EmployeeScenario_Preview";
        private const string ControllerPath = Project + "/Assets/CharacterAnimation/HJU_StoreCharacter.controller";
        private const string EventRosterPath = Project + "/Assets/CharacterAnimation/HJU_CustomerPedestrianRoster.asset";
        private const string Vendor = "Assets/ThirdParty/polyperfect/Low Poly Animated People/- Prefabs/";

        [MenuItem("OpenSourceTeam6/Customers/Create Employee Scenario Preview")]
        public static void Build()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Exit Play Mode before creating the preview.");
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) != null)
                throw new InvalidOperationException("The preview scene already exists. Open it directly.");

            var controller = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(ControllerPath);
            var eventRoster = AssetDatabase.LoadAssetAtPath<NpcCharacterRoster>(EventRosterPath);
            var employeePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(Vendor + "man_casual.prefab");
            var receiverPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(Vendor + "woman_casual.prefab");
            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            if (controller == null || eventRoster == null || employeePrefab == null || receiverPrefab == null || shader == null)
                throw new InvalidOperationException("The preview requires the store animation controller, character roster and prefabs, and URP Lit.");

            var previous = SceneManager.GetActiveScene();
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            try
            {
                SceneManager.SetActiveScene(scene);
                if (!AssetDatabase.IsValidFolder(Materials))
                    AssetDatabase.CreateFolder(Project + "/Scenes", "HJU_EmployeeScenario_Preview");
                var floor = MakeMaterial(shader, "Floor", new Color(0.22f, 0.30f, 0.38f));
                var trim = MakeMaterial(shader, "Trim", new Color(0.12f, 0.18f, 0.24f));
                var stage = MakeMaterial(shader, "Stage", new Color(0.48f, 0.60f, 0.67f));
                var ceramic = MakeMaterial(shader, "Ceramic", new Color(0.83f, 0.88f, 0.86f));
                var orange = MakeMaterial(shader, "Orange", new Color(0.91f, 0.51f, 0.22f));
                var teal = MakeMaterial(shader, "Teal", new Color(0.21f, 0.72f, 0.66f));

                var set = new GameObject("Studio").transform;
                Shape(set, "Floor", PrimitiveType.Cube, new Vector3(0, -0.12f, 0), new Vector3(12, 0.24f, 8), floor);
                Shape(set, "Back wall", PrimitiveType.Cube, new Vector3(0, 1.35f, 2.85f), new Vector3(12, 2.7f, 0.16f), stage);
                Shape(set, "Wall base", PrimitiveType.Cube, new Vector3(0, 0.18f, 2.72f), new Vector3(12, 0.34f, 0.08f), trim);
                Shape(set, "Wall stripe", PrimitiveType.Cube, new Vector3(0, 1.88f, 2.73f), new Vector3(12, 0.12f, 0.07f), teal);
                BuildCamera();
                AddLight("Key light", new Vector3(46f, -32f, 0f), 2f, Color.white, LightShadows.Soft);
                AddLight("Fill light", new Vector3(29f, 117f, 0f), 0.7f, new Color(0.70f, 0.83f, 1f), LightShadows.None);

                var employee = CreateCharacter(scene, employeePrefab, controller, "Employee", Vector3.zero, 180f);
                var receiver = CreateCharacter(scene, receiverPrefab, controller, "Customer for handoff", new Vector3(1.05f, 0f, -0.14f), -78f);
                var stations = new GameObject[11];
                var contacts = new Transform[stations.Length];
                var props = new GameObject("Scenario props").transform;

                Transform handoff = Register(stations, 1, props, "Handoff");
                var handoffProp = Shape(handoff, "Handoff item", PrimitiveType.Cube, new Vector3(0.20f, 0.82f, -0.42f),
                    new Vector3(0.16f, 0.12f, 0.12f), orange);
                contacts[1] = Anchor(handoff, "Handoff contact", new Vector3(0.5f, 1.05f, -0.25f));

                Transform shelf = Register(stations, 2, props, "Shelf");
                Shape(shelf, "Shelf plank", PrimitiveType.Cube, new Vector3(0.18f, 0.8f, -0.42f), new Vector3(1.04f, 0.08f, 0.34f), trim);
                Shape(shelf, "Shelf support left", PrimitiveType.Cube, new Vector3(-0.30f, 0.42f, -0.42f), new Vector3(0.05f, 0.80f, 0.05f), stage);
                Shape(shelf, "Shelf support right", PrimitiveType.Cube, new Vector3(0.65f, 0.42f, -0.42f), new Vector3(0.05f, 0.80f, 0.05f), stage);
                Shape(shelf, "Shelf product", PrimitiveType.Cube, new Vector3(0.39f, 0.96f, -0.42f), new Vector3(0.14f, 0.24f, 0.11f), teal);
                contacts[2] = Anchor(shelf, "Shelf surface", new Vector3(0.21f, 0.87f, -0.4f));
                SetUpStockShelf(shelf, trim, stage);

                Transform ground = Register(stations, 3, props, "Dropped item");
                var droppedProp = Shape(ground, "Dropped package", PrimitiveType.Cube, new Vector3(0.15f, 0.07f, -0.47f),
                    new Vector3(0.20f, 0.13f, 0.11f), orange);
                contacts[3] = Anchor(ground, "Package contact", droppedProp.localPosition);

                Transform bowl = Register(stations, 4, props, "Bowl");
                BuildTable(bowl, trim);
                Shape(bowl, "Bowl", PrimitiveType.Cylinder, new Vector3(0.14f, 0.86f, -0.48f),
                    new Vector3(0.22f, 0.06f, 0.22f), ceramic);
                Shape(bowl, "Food", PrimitiveType.Cylinder, new Vector3(0.14f, 0.93f, -0.48f),
                    new Vector3(0.15f, 0.02f, 0.15f), orange);
                Transform plate = Register(stations, 5, props, "Plate");
                BuildTable(plate, trim);
                Shape(plate, "Plate", PrimitiveType.Cylinder, new Vector3(0.14f, 0.81f, -0.48f),
                    new Vector3(0.26f, 0.018f, 0.26f), ceramic);
                Shape(plate, "Food", PrimitiveType.Cube, new Vector3(0.14f, 0.85f, -0.46f),
                    new Vector3(0.12f, 0.07f, 0.10f), orange);
                Transform drink = Register(stations, 6, props, "Drink");
                BuildTable(drink, trim);
                var drinkProp = Shape(drink, "Drink cup", PrimitiveType.Cylinder, new Vector3(0.14f, 0.91f, -0.48f),
                    new Vector3(0.11f, 0.12f, 0.11f), teal);
                Transform table = Register(stations, 7, props, "Cleaning table");
                BuildTable(table, trim);
                Shape(table, "Cleaning cloth", PrimitiveType.Cube, new Vector3(0.12f, 0.83f, -0.53f),
                    new Vector3(0.20f, 0.04f, 0.13f), teal);
                contacts[7] = Anchor(table, "Table surface", new Vector3(0.14f, 0.82f, -0.46f));

                Transform drain = Register(stations, 8, props, "Floor drain");
                Shape(drain, "Drain frame", PrimitiveType.Cylinder, new Vector3(0.11f, 0.02f, -0.47f),
                    new Vector3(0.27f, 0.018f, 0.27f), trim);
                for (int i = -2; i <= 2; i++)
                    Shape(drain, $"Grate {i + 3}", PrimitiveType.Cube, new Vector3(0.11f + i * 0.04f, 0.04f, -0.47f),
                        new Vector3(0.015f, 0.012f, 0.19f), ceramic);
                contacts[8] = Anchor(drain, "Drain contact", new Vector3(0.11f, 0.07f, -0.47f));

                Transform phone = Register(stations, 9, props, "Phone");
                var phoneProp = Shape(phone, "Phone prop", PrimitiveType.Cube, new Vector3(0.12f, 0.95f, -0.36f),
                    new Vector3(0.055f, 0.015f, 0.10f), trim);
                Shape(phoneProp, "Phone screen", PrimitiveType.Cube, new Vector3(0, 0.52f, 0),
                    new Vector3(0.88f, 0.075f, 0.86f), teal);

                Transform party = Register(stations, 10, props, "Celebration");
                for (int i = 0; i < 26; i++)
                {
                    float x = Mathf.Sin(i * 2.39996f) * (1.12f + 0.15f * (i % 3));
                    float z = 0.45f + Mathf.Cos(i * 2.39996f) * 0.63f;
                    var tile = Shape(party, $"Confetti {i + 1}", PrimitiveType.Cube,
                        new Vector3(x, 0.35f + i % 7 * 0.29f, z), new Vector3(0.055f, 0.014f, 0.065f),
                        i % 3 == 0 ? ceramic : i % 3 == 1 ? orange : teal);
                    tile.rotation = Quaternion.Euler(i * 47f, i * 19f, i * 23f);
                }

                var preview = new GameObject("Employee Scenario Preview").AddComponent<EmployeeScenarioPreview>();
                var serialized = new SerializedObject(preview);
                serialized.FindProperty("employee").objectReferenceValue = employee;
                serialized.FindProperty("receiver").objectReferenceValue = receiver;
                serialized.FindProperty("handoffProp").objectReferenceValue = handoffProp;
                serialized.FindProperty("droppedProp").objectReferenceValue = droppedProp;
                serialized.FindProperty("drinkProp").objectReferenceValue = drinkProp;
                serialized.FindProperty("phoneProp").objectReferenceValue = phoneProp;
                serialized.FindProperty("eventRoster").objectReferenceValue = eventRoster;
                SetArray(serialized.FindProperty("stationObjects"), stations);
                SetArray(serialized.FindProperty("contactPoints"), contacts);
                serialized.ApplyModifiedPropertiesWithoutUndo();
                for (int i = 1; i < stations.Length; i++)
                    stations[i].SetActive(i == 1);

                if (!EditorSceneManager.SaveScene(scene, ScenePath))
                    throw new InvalidOperationException("The employee scenario preview could not be saved.");
                Debug.Log($"Created {ScenePath}");
            }
            finally
            {
                EditorSceneManager.CloseScene(scene, true);
                if (previous.IsValid() && previous.isLoaded)
                    SceneManager.SetActiveScene(previous);
            }
        }

        public static string UpdateStockShelf()
        {
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            if (scene.path != ScenePath || scene.isDirty || EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Open the saved preview scene in Edit Mode before updating its shelf.");

            var preview = UnityEngine.Object.FindFirstObjectByType<EmployeeScenarioPreview>();
            var stations = new SerializedObject(preview).FindProperty("stationObjects");
            var shelf = (GameObject)stations.GetArrayElementAtIndex(2).objectReferenceValue;
            var trim = AssetDatabase.LoadAssetAtPath<Material>($"{Materials}/Trim.mat");
            var stage = AssetDatabase.LoadAssetAtPath<Material>($"{Materials}/Stage.mat");
            SetUpStockShelf(shelf.transform, trim, stage);
            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene)) throw new InvalidOperationException("Could not save preview shelf.");
            return "Aligned stock preview with the store's four shelf heights.";
        }

        private static void SetUpStockShelf(Transform shelf, Material trim, Material stage)
        {
            const string snackAssets = "Assets/SellableItems/01_CurrentlySold/02_Snack/";
            var waffle = AssetDatabase.LoadAssetAtPath<GameObject>(snackAssets + "Waffle.prefab");
            var donut = AssetDatabase.LoadAssetAtPath<GameObject>(snackAssets + "White_Donut_Sprinkles_1.prefab");
            var chocolate = AssetDatabase.LoadAssetAtPath<GameObject>(snackAssets + "Chocolate_Bar_1.prefab");
            float[] levels = { 0.42f, 0.82f, 1.22f, 1.62f };
            GameObject[] examples = { waffle, waffle, donut, chocolate };
            for (int i = 0; i < levels.Length; i++)
            {
                string name = i == 1 ? "Shelf plank" : $"Shelf plank {i + 1}";
                ResizeShelfPart(shelf, name, new Vector3(0.18f, levels[i] - 0.026f, -0.66f),
                    new Vector3(1.14f, 0.052f, 0.37f), trim);
                for (int slot = 0; slot < 3; slot++)
                {
                    if (i == 2 && slot == 1) continue;
                    string demoName = $"Shelf display {i + 1}.{slot + 1}";
                    var prop = shelf.Find(demoName);
                    if (prop == null) prop = Anchor(shelf, demoName, Vector3.zero);
                    SetShelfProduct(prop, examples[i], new Vector3(-0.19f + slot * 0.32f, levels[i], -0.69f));
                }
            }
            ResizeShelfPart(shelf, "Shelf support left", new Vector3(-0.38f, 0.84f, -0.66f),
                new Vector3(0.05f, 1.68f, 0.36f), stage);
            ResizeShelfPart(shelf, "Shelf support right", new Vector3(0.74f, 0.84f, -0.66f),
                new Vector3(0.05f, 1.68f, 0.36f), stage);
            var contact = shelf.Find("Stock contact");
            if (contact == null) contact = Anchor(shelf, "Stock contact", Vector3.zero);
            contact.localPosition = new Vector3(0.13f, 1.26f, -0.38f);
            SetShelfProduct(shelf.Find("Shelf product"), donut, new Vector3(0.13f, 1.22f, -0.59f));
        }

        private static void ResizeShelfPart(Transform shelf, string name, Vector3 position, Vector3 size, Material material)
        {
            var part = shelf.Find(name);
            if (part == null) part = Shape(shelf, name, PrimitiveType.Cube, position, size, material);
            part.localPosition = position;
            part.localScale = size;
        }

        private static void SetShelfProduct(Transform target, GameObject prefab, Vector3 position)
        {
            if (target == null) return;
            target.localPosition = position;
            if (prefab == null) return;
            var source = prefab.GetComponentInChildren<MeshRenderer>(true);
            if (source == null || !source.TryGetComponent(out MeshFilter sourceMesh) || sourceMesh.sharedMesh == null) return;

            if (!target.TryGetComponent(out MeshFilter mesh)) mesh = target.gameObject.AddComponent<MeshFilter>();
            if (!target.TryGetComponent(out MeshRenderer renderer)) renderer = target.gameObject.AddComponent<MeshRenderer>();
            mesh.sharedMesh = sourceMesh.sharedMesh;
            renderer.sharedMaterials = source.sharedMaterials;
            Vector3 size = mesh.sharedMesh.bounds.size;
            target.localScale = Vector3.one * (0.17f / Mathf.Max(size.x, size.y, size.z));
            target.localRotation = source.transform.rotation;
            target.localPosition += Vector3.up * (position.y - renderer.bounds.min.y + target.parent.position.y);
        }

        private static void BuildCamera()
        {
            var o = new GameObject("Preview Camera") { tag = "MainCamera" };
            var camera = o.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.13f, 0.19f, 0.25f);
            camera.orthographic = true;
            camera.orthographicSize = 2.55f;
            camera.transform.position = new Vector3(2.3f, 2.85f, -7.2f);
            camera.transform.LookAt(new Vector3(-0.1f, 1.05f, 0.3f));
        }

        private static void AddLight(string name, Vector3 angles, float intensity, Color color, LightShadows shadows)
        {
            var light = new GameObject(name).AddComponent<Light>();
            light.type = LightType.Directional;
            light.transform.rotation = Quaternion.Euler(angles);
            light.intensity = intensity;
            light.color = color;
            light.shadows = shadows;
        }

        private static NpcCharacterAnimation CreateCharacter(Scene scene, GameObject prefab,
            RuntimeAnimatorController controller, string name, Vector3 position, float yaw)
        {
            var visual = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            visual.name = name;
            visual.transform.SetPositionAndRotation(position, Quaternion.Euler(0f, yaw, 0f));
            foreach (Behaviour behaviour in visual.GetComponentsInChildren<Behaviour>(true))
                if (behaviour != null && (behaviour is NavMeshAgent ||
                    behaviour.GetType().Name.EndsWith("_WanderScript", StringComparison.Ordinal)))
                {
                    behaviour.enabled = false;
                    PrefabUtility.RecordPrefabInstancePropertyModifications(behaviour);
                }
            foreach (Collider collider in visual.GetComponentsInChildren<Collider>(true))
            {
                collider.enabled = false;
                PrefabUtility.RecordPrefabInstancePropertyModifications(collider);
            }
            foreach (Rigidbody body in visual.GetComponentsInChildren<Rigidbody>(true))
            {
                body.isKinematic = true;
                PrefabUtility.RecordPrefabInstancePropertyModifications(body);
            }
            var animator = visual.GetComponentInChildren<Animator>(true);
            if (animator == null)
                throw new InvalidOperationException($"{prefab.name} has no Animator.");
            animator.runtimeAnimatorController = controller;
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            PrefabUtility.RecordPrefabInstancePropertyModifications(animator);
            PrefabUtility.RecordPrefabInstancePropertyModifications(visual);
            PrefabUtility.RecordPrefabInstancePropertyModifications(visual.transform);
            return animator.gameObject.AddComponent<NpcCharacterAnimation>();
        }

        private static Transform Shape(Transform parent, string name, PrimitiveType shape, Vector3 localPosition,
            Vector3 size, Material material)
        {
            var o = GameObject.CreatePrimitive(shape);
            o.name = name;
            o.transform.SetParent(parent, false);
            o.transform.localPosition = localPosition;
            o.transform.localScale = size;
            o.GetComponent<Renderer>().sharedMaterial = material;
            UnityEngine.Object.DestroyImmediate(o.GetComponent<Collider>());
            return o.transform;
        }

        private static Transform Anchor(Transform parent, string name, Vector3 localPosition)
        {
            var anchor = new GameObject(name).transform;
            anchor.SetParent(parent, false);
            anchor.localPosition = localPosition;
            return anchor;
        }

        private static Transform Register(GameObject[] stations, int index, Transform parent, string name)
        {
            var root = Anchor(parent, name, Vector3.zero);
            stations[index] = root.gameObject;
            return root;
        }

        private static void BuildTable(Transform parent, Material material)
        {
            Shape(parent, "Table top", PrimitiveType.Cube, new Vector3(0.1f, 0.74f, -0.54f),
                new Vector3(1f, 0.11f, 0.51f), material);
            Shape(parent, "Table legs left", PrimitiveType.Cube, new Vector3(-0.32f, 0.35f, -0.54f),
                new Vector3(0.06f, 0.70f, 0.45f), material);
            Shape(parent, "Table legs right", PrimitiveType.Cube, new Vector3(0.52f, 0.35f, -0.54f),
                new Vector3(0.06f, 0.70f, 0.45f), material);
        }

        private static Material MakeMaterial(Shader shader, string name, Color color)
        {
            string path = $"{Materials}/{name}.mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material != null) return material;
            material = new Material(shader) { name = name, color = color };
            material.SetFloat("_Smoothness", 0.12f);
            AssetDatabase.CreateAsset(material, path);
            return material;
        }

        private static void SetArray(SerializedProperty property, UnityEngine.Object[] values)
        {
            property.arraySize = values.Length;
            for (int i = 0; i < values.Length; i++)
                property.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
        }
    }
}
