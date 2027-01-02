// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AvatarTools.Obfuscation.Editor;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using VRC.SDK3.Avatars.Components;

namespace AvatarTools.Obfuscation.Validation
{
    public static partial class GuardValidation
    {
        private static void AnimatorOrderTests()
        {
            Run("Animator reordering preserves persistent graph semantics and source bytes", AnimatorOrderGraph);
            Run("Animator playback retains defaults and competing transition priority", AnimatorOrderPlayback);
            Run("Animator reordering retains synced state overrides and override clip keys", AnimatorOrderOverrides);
            Run("Animator order and layout are opt-in, seeded and repeatable", AnimatorOrderSeeds);
            Run("Ambiguous state names retain order across branches", AnimatorOrderAmbiguity);
            Run("Reorder-only SDK completion copies late controllers exactly once", AnimatorOrderLate);
        }

        private static AvatarBuildObfuscator AnimatorOrderOptions(GameObject root)
        {
            var marker = root.GetComponent<AvatarBuildObfuscator>();
            Check(!marker.reorderAnimator, "Animator reordering should be opt-in");
            marker.renameAssets = marker.renameAnimatorInternals = marker.renameParameters = marker.renameGameObjects = false;
            marker.reorderAnimator = true;
            return marker;
        }

        private static AnimatorController OrderedCopy(AnimatorController original, string user = "Order",
            bool enabled = true, bool randomized = false)
        {
            var root = Root();
            var marker = AnimatorOrderOptions(root);
            marker.userName = user;
            marker.reorderAnimator = enabled;
            marker.randomizeEachBuild = randomized;
            var animator = root.AddComponent<Animator>();
            animator.runtimeAnimatorController = original;
            var report = Process(root);
            var result = (AnimatorController)animator.runtimeAnimatorController;
            if (!enabled)
                Check(report.MovedStateSlots == 0 && report.MovedMachineSlots == 0, "Disabled reordering reported moves");
            Check(result != original && result.layers[0].stateMachine != original.layers[0].stateMachine,
                "Controller or machine is shared");
            return result;
        }

        private static IEnumerable<(string, Vector3)> AnimatorLayout(AnimatorStateMachine machine)
        {
            foreach (var value in machine.states) yield return (value.state.name, value.position);
            foreach (var value in machine.stateMachines)
            {
                yield return (value.stateMachine.name, value.position);
                foreach (var nested in AnimatorLayout(value.stateMachine)) yield return nested;
            }
        }

        private static void AnimatorOrderGraph()
        {
            string path = Folder + "/Fixtures/Order_" + Guid.NewGuid().ToString("N") + ".controller";
            var controller = AnimatorController.CreateAnimatorControllerAtPath(path);
            controller.AddParameter("Blend", AnimatorControllerParameterType.Float);
            var source = controller.layers[0].stateMachine;
            var end = source.AddState("End");
            var start = source.AddState("Start");
            source.defaultState = start;
            var a = source.AddStateMachine("A");
            var b = source.AddStateMachine("B");
            var first = a.AddState("First");
            var second = a.AddState("Second");
            a.defaultState = second;
            b.defaultState = b.AddState("Third");
            var tree = new BlendTree { name = "Tree", blendParameter = "Blend", useAutomaticThresholds = false };
            AssetDatabase.AddObjectToAsset(tree, controller);
            foreach (string name in new[] { "Low", "High" })
            {
                var clip = new AnimationClip { name = name };
                AssetDatabase.AddObjectToAsset(clip, controller);
                tree.AddChild(clip, name == "Low" ? 0f : 1f);
            }
            start.motion = tree;
            var driver = start.AddStateMachineBehaviour<VRCAvatarParameterDriver>();
            var control = start.AddStateMachineBehaviour<VRCAnimatorLayerControl>();
            source.AddEntryTransition(a).AddCondition(AnimatorConditionMode.Greater, .9f, "Blend");
            source.AddEntryTransition(end).AddCondition(AnimatorConditionMode.Greater, .8f, "Blend");
            start.AddTransition(a).AddCondition(AnimatorConditionMode.Greater, .2f, "Blend");
            start.AddTransition(end).AddCondition(AnimatorConditionMode.Greater, .1f, "Blend");
            second.AddTransition(first).AddCondition(AnimatorConditionMode.Less, .5f, "Blend");
            first.AddExitTransition().AddCondition(AnimatorConditionMode.Less, .4f, "Blend");
            source.AddStateMachineTransition(a, b).AddCondition(AnimatorConditionMode.Less, .25f, "Blend");
            source.AddStateMachineTransition(a, end).AddCondition(AnimatorConditionMode.Less, .35f, "Blend");
            foreach (var asset in AssetDatabase.LoadAllAssetsAtPath(path))
            { EditorUtility.SetDirty(asset); AssetDatabase.SaveAssetIfDirty(asset); }
            var bytes = File.ReadAllBytes(path);
            var original = AnimatorLayout(source).ToArray();
            var copy = OrderedCopy(controller).layers[0].stateMachine;
            var entry = copy.defaultState;
            var destination = copy.states[1].state;
            var copiedA = copy.stateMachines[1].stateMachine;
            var copiedB = copy.stateMachines[0].stateMachine;
            Check(copy.states[0].state == entry && entry != start && entry.name == "Start" &&
                destination != end && destination.name == "End", "Default state changed or order retained");
            Check(copiedA != a && copiedB != b && copiedA.name == "A" && copiedB.name == "B" &&
                copiedA.states[0].state == copiedA.defaultState && copiedA.defaultState.name == "Second" &&
                copiedA.defaultState.transitions.Single().destinationState == copiedA.states[1].state &&
                copiedA.states[1].state.transitions.Single().isExit, "Nested entry, destination or exit changed");
            Check(copy.entryTransitions.Length == 2 && copy.entryTransitions[0].destinationStateMachine == copiedA &&
                copy.entryTransitions[1].destinationState == destination, "Entry priority changed");
            Check(entry.transitions.Length == 2 && entry.transitions[0].destinationStateMachine == copiedA &&
                entry.transitions[1].destinationState == destination && entry.transitions[0] != start.transitions[0] &&
                entry.transitions[0].conditions.Single().threshold == .2f, "State priority or condition changed");
            var outgoing = copy.GetStateMachineTransitions(copiedA);
            Check(outgoing.Length == 2 && outgoing[0].destinationStateMachine == copiedB &&
                outgoing[1].destinationState == destination, "Child-machine transition table changed");
            Check(entry.behaviours.Length == 2 && entry.behaviours[0] is VRCAvatarParameterDriver &&
                entry.behaviours[1] is VRCAnimatorLayerControl && entry.behaviours[0] != driver &&
                entry.behaviours[1] != control, "Behaviour order changed or shared");
            var blend = (BlendTree)entry.motion;
            Check(blend != tree && blend.children.Select(c => c.motion.name).SequenceEqual(new[] { "Low", "High" }) &&
                blend.children.Select(c => c.threshold).SequenceEqual(new[] { 0f, 1f }) &&
                blend.children[0].motion != tree.children[0].motion, "Blend order, thresholds or isolation changed");
            Check(source.defaultState == start && original.SequenceEqual(AnimatorLayout(source)) &&
                !EditorUtility.IsDirty(source) && !EditorUtility.IsDirty(a), "Source graph changed");
            foreach (var asset in AssetDatabase.LoadAllAssetsAtPath(path)) AssetDatabase.SaveAssetIfDirty(asset);
            Check(bytes.SequenceEqual(File.ReadAllBytes(path)), "Forced save changed source bytes");
        }

        private static void AnimatorOrderPlayback()
        {
            var source = Track(new AnimatorController { name = "Playback" });
            source.AddLayer("Base");
            source.AddParameter("Go", AnimatorControllerParameterType.Bool);
            source.AddParameter("Stop", AnimatorControllerParameterType.Bool);
            var machine = source.layers[0].stateMachine;
            AnimatorState State(string name, float value)
            {
                var clip = Track(new AnimationClip { name = name + "Clip" });
                AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("Probe", typeof(Transform), "m_LocalScale.x"),
                    AnimationCurve.Constant(0, 1, value));
                var state = machine.AddState(name);
                state.motion = clip;
                return state;
            }
            var other = State("Other", 5);
            var idle = State("Idle", 2);
            var run = State("Run", 3);
            var stop = State("StopState", 4);
            machine.defaultState = idle;
            void Condition(AnimatorStateTransition transition, string name)
            {
                transition.hasExitTime = false;
                transition.duration = 0;
                transition.AddCondition(AnimatorConditionMode.If, 0, name);
            }
            Condition(idle.AddTransition(run), "Go");
            Condition(idle.AddTransition(other), "Go");
            Condition(machine.AddAnyStateTransition(stop), "Stop");
            Condition(machine.AddAnyStateTransition(other), "Stop");
            var copy = OrderedCopy(source);
            var output = copy.layers[0].stateMachine;
            Check(!output.states.Select(s => s.state.name).SequenceEqual(machine.states.Select(s => s.state.name)) &&
                output.anyStateTransitions.Select(t => t.destinationState.name).SequenceEqual(new[] { "StopState", "Other" }),
                "State order unchanged or Any State priority changed");
            foreach (var controller in new[] { source, copy })
            {
                var animator = Track(new GameObject("Playback")).AddComponent<Animator>();
                var probe = new GameObject("Probe").transform;
                probe.SetParent(animator.transform, false);
                var graph = PlayableGraph.Create("Animator order");
                try
                {
                    graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                    var playable = AnimatorControllerPlayable.Create(graph, controller);
                    AnimationPlayableOutput.Create(graph, "Output", animator).SetSourcePlayable(playable);
                    graph.Play();
                    void Step(string signal, string expected, float scale)
                    {
                        if (signal != null) playable.SetBool(signal, true);
                        graph.Evaluate(.04f);
                        if (signal != null) playable.SetBool(signal, false);
                        graph.Evaluate(.04f);
                        int hash = playable.GetCurrentAnimatorStateInfo(0).shortNameHash;
                        Check(hash == Animator.StringToHash(expected) && Mathf.Approximately(probe.localScale.x, scale),
                            "Wrong state or pose at " + expected + (controller == source ? " (source)" : " (copy)") +
                            ", state hash=" + hash + ", scale=" + probe.localScale.x);
                    }
                    Step(null, "Idle", 2);
                    Step("Go", "Run", 3);
                    Step("Stop", "StopState", 4);
                }
                finally { graph.Destroy(); }
            }
        }

        private static void AnimatorOrderOverrides()
        {
            var root = Root();
            AnimatorOrderOptions(root).renameAnimatorInternals = true;
            var clip = Track(new AnimationClip { name = "BaseClip" });
            var source = Controller(root, clip);
            var machine = source.layers[0].stateMachine;
            var entry = machine.states[0].state;
            machine.AddState("Second");
            machine.defaultState = entry;
            source.AddLayer("Synced");
            var layers = source.layers;
            layers[1].syncedLayerIndex = 0;
            var over = Track(new AnimationClip { name = "SyncClip" });
            var behaviour = Track(ScriptableObject.CreateInstance<VRCAnimatorLayerControl>());
            layers[1].SetOverrideMotion(entry, over);
            layers[1].SetOverrideBehaviours(entry, new StateMachineBehaviour[] { behaviour });
            source.layers = layers;
            var wrapper = Track(new AnimatorOverrideController(source));
            var replacement = Track(new AnimationClip { name = "Replacement" });
            wrapper[clip] = replacement;
            var animator = root.GetComponent<Animator>();
            animator.runtimeAnimatorController = wrapper;
            Process(root);
            var result = (AnimatorOverrideController)animator.runtimeAnimatorController;
            var copy = (AnimatorController)result.runtimeAnimatorController;
            var moved = copy.layers[0].stateMachine.states[1].state;
            var sync = copy.layers[1];
            Check(moved != entry && UsernameNameGenerator.IsGeneratedName(moved.name) && moved == copy.layers[0].stateMachine.defaultState &&
                UsernameNameGenerator.IsGeneratedName(sync.name) && sync.syncedLayerIndex == 0 && sync.GetOverrideMotion(moved) != over &&
                sync.GetOverrideMotion(moved).name == "SyncClip", "Synced layer target or motion changed");
            var copiedBehaviour = sync.GetOverrideBehaviours(moved).Single();
            Check(copiedBehaviour != behaviour && copiedBehaviour is VRCAnimatorLayerControl,
                "Synced behaviour lost or shared");
            var mapped = result[(AnimationClip)moved.motion];
            Check(result != wrapper && copy != source && mapped != replacement && mapped.name == replacement.name &&
                wrapper[clip] == replacement && source.layers[1].GetOverrideMotion(entry) == over &&
                machine.states[0].state == entry, "Override keys, override clip or source isolation changed");
        }

        private static void AnimatorOrderSeeds()
        {
            var source = Track(new AnimatorController { name = "Seed" });
            source.AddLayer("Layer");
            var machine = source.layers[0].stateMachine;
            for (int i = 0; i < 9; i++) machine.AddState("State" + i);
            machine.defaultState = machine.states[4].state;
            var original = AnimatorLayout(machine).ToArray();
            (string, Vector3)[] Layout(string user, bool enabled = true, bool randomized = false)
                => AnimatorLayout(OrderedCopy(source, user, enabled, randomized).layers[0].stateMachine).ToArray();
            var first = Layout("SeedA");
            Check(original.SequenceEqual(Layout("SeedA", false)), "Disabled switch changed layout or order");
            Check(!first.Select(v => v.Item1).SequenceEqual(original.Select(v => v.Item1)) &&
                first.Select(v => v.Item2).Distinct().Count() == first.Length &&
                first.SequenceEqual(Layout("SeedA")), "Order or layout is unchanged, overlapping or unstable");
            Check(!first.SequenceEqual(Layout("SeedB")) && !Layout("SeedA", true, true).SequenceEqual(Layout("SeedA", true, true)),
                "Username or per-build randomization ignored");
            Check(original.SequenceEqual(AnimatorLayout(machine)), "Repeated builds mutated the source");
        }

        private static void AnimatorOrderAmbiguity()
        {
            var source = Track(new AnimatorController { name = "Ambiguous" });
            source.AddLayer("Layer");
            var machine = source.layers[0].stateMachine;
            machine.defaultState = machine.AddState("Root");
            machine.AddState("Another");
            foreach (string name in new[] { "First", "Second" })
            {
                var branch = machine.AddStateMachine(name);
                branch.defaultState = branch.AddState("Duplicate");
            }
            var copy = OrderedCopy(source).layers[0].stateMachine;
            Check(AnimatorLayout(machine).Select(v => v.Item1).SequenceEqual(AnimatorLayout(copy).Select(v => v.Item1)),
                "Ambiguous short-name lookup order changed");
        }

        private static void AnimatorOrderLate()
        {
            var root = Root();
            AnimatorOrderOptions(root);
            var descriptor = root.AddComponent<VRCAvatarDescriptor>();
            var source = Controller(root, Track(new AnimationClip { name = "Before" }));
            source.layers[0].stateMachine.AddState("Second");
            source.layers[0].stateMachine.defaultState = source.layers[0].stateMachine.states[0].state;
            Process(root);
            var animator = root.GetComponent<Animator>();
            var before = (AnimatorController)animator.runtimeAnimatorController;
            var original = AnimatorLayout(before.layers[0].stateMachine).ToArray();
            var late = Track(new AnimatorController { name = "After" });
            late.AddLayer("Layer");
            var machine = late.layers[0].stateMachine;
            machine.defaultState = machine.AddState("State");
            machine.AddState("Late");
            descriptor.baseAnimationLayers = new[] { new VRCAvatarDescriptor.CustomAnimLayer {
                type = VRCAvatarDescriptor.AnimLayerType.Action, animatorController = late, isDefault = false } };
            Check(new BuildAuditCompletion().OnPreprocessAvatar(root), "Late completion failed");
            var result = (AnimatorController)descriptor.baseAnimationLayers[0].animatorController;
            Check(result != late && result.layers[0].stateMachine.states[0].state.name == "Late" &&
                machine.states[0].state.name == "State" && animator.runtimeAnimatorController == before &&
                original.SequenceEqual(AnimatorLayout(before.layers[0].stateMachine)), "Late source or prior copy changed");
        }
    }
}
