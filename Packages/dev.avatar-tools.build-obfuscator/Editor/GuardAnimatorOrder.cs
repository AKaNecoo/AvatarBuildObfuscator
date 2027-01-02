// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace AvatarTools.Obfuscation.Editor
{
    public sealed partial class GuardProcessor
    {
        private readonly HashSet<AnimatorStateMachine> arrangedMachines = new HashSet<AnimatorStateMachine>();

        private void ReorderAnimatorController(AnimatorController controller)
        {
            if (!owned.Contains(controller)) return;
            if (unknownDriver && settings.GlobalMode == ProtectionMode.Conservative)
            {
                report.Note("动画内部重排：保守模式保留未知驱动的状态机顺序和布局");
                return;
            }

            // Synced layers use the base graph. Their overrides refer to the
            // actual state objects. Never rebuild layers or touch override tables.
            foreach (var layer in controller.layers)
            {
                if (layer.syncedLayerIndex >= 0 || layer.stateMachine == null || arrangedMachines.Contains(layer.stateMachine))
                    continue;
                ReorderAnimatorLayer(layer.stateMachine);
            }
        }

        private void ReorderAnimatorLayer(AnimatorStateMachine rootMachine)
        {
            var graph = new List<(AnimatorStateMachine machine, ChildAnimatorState[] states, ChildAnimatorStateMachine[] children)>();
            var machines = new HashSet<AnimatorStateMachine>();
            var stateNames = new HashSet<int>();
            bool shuffleStates = true, shuffleMachines = true;

            // Inspect the complete layer before writing. A shared or malformed
            // graph may still be under construction during recursive cloning.
            bool Collect(AnimatorStateMachine machine)
            {
                if (machine == null || !owned.Contains(machine) || !machines.Add(machine) || arrangedMachines.Contains(machine))
                    return false;
                var states = machine.states;
                var children = machine.stateMachines;
                graph.Add((machine, states, children));
                // Short-name lookup can select the first matching state in a
                // different branch. Nested Any State lists can also be flattened.
                if (machine != rootMachine && machine.anyStateTransitions.Length != 0) shuffleMachines = false;
                foreach (var item in states)
                {
                    var state = item.state;
                    if (state == null || !owned.Contains(state)) return false;
                    if (string.IsNullOrEmpty(state.name) || !stateNames.Add(Animator.StringToHash(state.name)))
                        shuffleStates = shuffleMachines = false;
                }
                var entry = machine.defaultState;
                if (entry == null ? states.Length != 0 : !states.Any(s => s.state == entry))
                    return false;
                foreach (var item in children)
                    if (!Collect(item.stateMachine)) return false;
                return true;
            }

            if (!Collect(rootMachine))
            {
                report.Note("动画内部重排：保留引用、所有权或默认状态不明确的动画层");
                return;
            }
            if (!shuffleMachines) report.Note("动画内部重排：重复状态名或嵌套 Any State 保留相关顺序");

            foreach (var (machine, states, children) in graph)
            {
                arrangedMachines.Add(machine);
                int count = states.Length + children.Length;
                if (count == 0) continue;
                var entry = machine.defaultState;
                var random = new System.Random(names.NextSeed());
                int columns = (int)Math.Ceiling(Math.Sqrt(count));
                float top = Mathf.Max(machine.entryPosition.y, machine.exitPosition.y,
                    machine.anyStatePosition.y, machine.parentStateMachinePosition.y) + 100f;
                Vector3 Position(int slot) => new Vector3(
                    80 + 320 * (slot % columns) + 12 * random.Next(6),
                    top + 120 * (slot / columns) + 8 * random.Next(6), 0);

                // Only the two containment arrays are permuted. Transition
                // priorities, behaviour lists and BlendTree child order are data.
                if (states.Length != 0)
                {
                    var reordered = shuffleStates && states.Length > 1
                        ? ShuffledIndices(states.Length).Select(i => states[i]).ToArray() : states;
                    for (int i = 0; i < reordered.Length; i++) reordered[i].position = Position(i);
                    machine.states = reordered;
                    for (int i = 0; i < reordered.Length; i++)
                        if (reordered[i].state != states[i].state) report.MovedStateSlots++;
                }
                if (children.Length != 0)
                {
                    // A child-only machine may rely on the first child for entry.
                    var reordered = shuffleMachines && entry != null && children.Length > 1
                        ? ShuffledIndices(children.Length).Select(i => children[i]).ToArray() : children;
                    for (int i = 0; i < reordered.Length; i++) reordered[i].position = Position(states.Length + i);
                    machine.stateMachines = reordered;
                    for (int i = 0; i < reordered.Length; i++)
                        if (reordered[i].stateMachine != children[i].stateMachine) report.MovedMachineSlots++;
                }
                if (machine.defaultState != entry) machine.defaultState = entry;
                EditorUtility.SetDirty(machine);
            }
        }
    }
}
