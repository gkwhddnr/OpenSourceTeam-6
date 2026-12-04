using System;
using System.Collections.Generic;
using System.Linq;
using OpenSourceTeam6.Customers.Unity;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace OpenSourceTeam6.Customers.Editor
{
    public static class StoreEventAnimationBuilder
    {
        private const string Animations = "Assets/ThirdParty/polyperfect/Low Poly Animated People/- Animations/";
        private const string Common = "Common_Animations/Common_Animation_Set.fbx";
        private const string CrouchedIdle = "In Place/Idles/Idle_Crouching.fbx";
        private const string WornOutIdle = "In Place/Idles/Idle_HardDay.fbx";
        private const string ForwardFall = "In Place/Deaths/Death_FallForwards.fbx";
        private const string ControllerPath =
            "Assets/_Project/HaJongUk/Assets/CharacterAnimation/HJU_StoreCharacter.controller";

        private static readonly (NpcAnimationState State, string File, string Clip)[] Motions =
        {
            (NpcAnimationState.Handoff, Common, "Standing_Idle"),
            (NpcAnimationState.ShelfSweep, Common, "Standing_Idle"),
            (NpcAnimationState.GroundPickup, CrouchedIdle, "Idle_Crouching"),
            (NpcAnimationState.EatBowl, Common, "Sitting_Eating_Bowl"),
            (NpcAnimationState.EatPlate, Common, "Sitting_Eating_Plate"),
            (NpcAnimationState.Drink, Common, "Sitting_Drinking"),
            (NpcAnimationState.CleanTable, Common, "Cleaning_Table"),
            (NpcAnimationState.CrouchInteract, CrouchedIdle, "Idle_Crouching"),
            (NpcAnimationState.Sneak, "In Place/Locomotion/Walk_Crouching.fbx", "Walk_Crouching"),
            (NpcAnimationState.NinjaSprint, "In Place/Ninja/Ninja_Run.fbx", "Ninja_Run"),
            (NpcAnimationState.Suspicious, Common, "Standing_Idle"),
            (NpcAnimationState.StopGesture, Common, "Standing_Idle"),
            (NpcAnimationState.Surrender, Common, "Standing_Idle"),
            (NpcAnimationState.PhoneCall, Common, "Standing_Mobile_Calling"),
            (NpcAnimationState.WalkTexting, Common, "Walking_Mobile_Texting"),
            (NpcAnimationState.IdleTexting, "In Place/Idles/Idle_Texting.fbx", "Idle_Texting"),
            (NpcAnimationState.ThumbsUp, Common, "Thumbs_Up_Gesture"),
            (NpcAnimationState.Celebrate, Common, "Standing_Dancing"),
            (NpcAnimationState.Confetti, Common, "Standing_Idle"),
            (NpcAnimationState.FallReaction, ForwardFall, "Death"),
            (NpcAnimationState.Lonely, WornOutIdle, "Idle_HardDay"),
            (NpcAnimationState.Warn, Common, "Standing_Shouting"),
            (NpcAnimationState.StockSlip, Common, "Standing_Idle"),
            (NpcAnimationState.WalkFall, ForwardFall, "Death"),
            (NpcAnimationState.WalkFallRecover, Common, "Standing_Idle"),
            (NpcAnimationState.DiningStandUp, Common, "Sitting-Idle")
        };

        [MenuItem("OpenSourceTeam6/Store/Apply Event Animation States")]
        private static void ApplyFromMenu() => Debug.Log(Apply());

        public static string Apply()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Exit Play Mode before changing the controller.");

            var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
            if (controller == null || controller.layers.Length == 0)
                throw new InvalidOperationException($"Animator controller is missing or empty: {ControllerPath}");

            // Resolve everything before making any changes so a missing vendor clip does not leave a partial asset.
            var sourceClips = new Dictionary<string, AnimationClip[]>(StringComparer.Ordinal);
            var motions = new List<(NpcAnimationState State, AnimationClip Clip)>(Motions.Length);
            foreach (var motion in Motions)
            {
                if (!sourceClips.TryGetValue(motion.File, out var clips))
                {
                    clips = AssetDatabase.LoadAllAssetsAtPath(Animations + motion.File).OfType<AnimationClip>().ToArray();
                    sourceClips.Add(motion.File, clips);
                }

                var clip = Array.Find(clips, candidate => candidate.name == motion.Clip && !candidate.legacy);
                if (clip == null || !clip.humanMotion)
                    throw new InvalidOperationException($"Humanoid animation '{motion.Clip}' is missing in {motion.File}.");
                motions.Add((motion.State, clip));
            }

            AnimatorControllerLayer layer = controller.layers[0];
            AnimatorStateMachine machine = layer.stateMachine;
            Undo.RecordObjects(new UnityEngine.Object[] { controller, machine }, "Apply store event animations");
            var states = machine.states.ToDictionary(child => child.state.name, child => child.state, StringComparer.Ordinal);
            for (int i = 0; i < motions.Count; i++)
            {
                var motion = motions[i];
                string stateName = motion.State.ToString();
                if (!states.TryGetValue(stateName, out AnimatorState state))
                    state = machine.AddState(stateName, new Vector3(650f + (i % 4) * 240f, 80f + (i / 4) * 67f));
                else
                    Undo.RecordObject(state, "Assign store event motion");
                state.motion = motion.Clip;
                if (motion.State == NpcAnimationState.WalkFall)
                    state.speed = motion.Clip.length / NpcMistakeMotion.WalkFallDescentSeconds;
                else if (motion.State == NpcAnimationState.WalkFallRecover)
                    state.speed = 1f;
                EditorUtility.SetDirty(state);
            }

            if (!layer.iKPass)
            {
                var layers = controller.layers;
                layers[0].iKPass = true;
                controller.layers = layers;
            }
            EditorUtility.SetDirty(machine);
            EditorUtility.SetDirty(controller);
            AssetDatabase.SaveAssetIfDirty(controller);
            return $"Configured {motions.Count} event and ending states in {ControllerPath}.";
        }
    }
}
