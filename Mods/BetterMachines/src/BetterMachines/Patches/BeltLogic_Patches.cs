using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace FasterMachines
{
    //Original author: xiaoye97, modified heavily.

    [HarmonyPatch]
    public static class BeltLogic_Patches
    {
        public delegate void RefAction<T1>(ref T1 arg1);

        public delegate void RefAction<in T1, T2>(T1 arg1, ref T2 arg2);

        public delegate void RefAction<in T1, T2, T3>(T1 arg1, ref T2 arg2, ref T3 arg3);


        private static readonly HashSet<string> patchedBatchMethods = new HashSet<string>();
        private static int shapesPerTier;
        private static int sourceBatchOffset = -1;
        private static int customBatchOffset = -1;
        private static int customBeltId;
        private static Material[] customMaterials;
        private static Mesh[] customMeshes;

        #region Belt Color

        public static void AddMatAndMesh(int itemId, int beltSpeed)
        {
            var builtin = Configs.builtin;
            if (builtin == null)
            {
                BetterMachinesPlugin.logger.LogWarning("Belt resources not available; using vanilla belt visuals.");
                customBatchOffset = -1;
                return;
            }

            var materials = builtin.beltMat;
            var meshes = builtin.beltMesh;

            // Both assets and geometry must use the same array index. If a
            // different game or mod changes the layout, keep vanilla rendering.
            customBatchOffset = -1;
            if (shapesPerTier <= 0 || sourceBatchOffset < 0 ||
                !patchedBatchMethods.IsSupersetOf(new[] { "CreateRenderingBatches", "Draw", "ClearStates", "DestroyRenderingBatches" }) ||
                materials == null || meshes == null || materials.Length != meshes.Length ||
                materials.Length % shapesPerTier != 0 || sourceBatchOffset % shapesPerTier != 0 ||
                sourceBatchOffset + shapesPerTier > materials.Length)
            {
                BetterMachinesPlugin.logger.LogWarning("Cannot extend belt rendering layout safely; using vanilla belt visuals.");
                return;
            }

            // Recognize our actual assets, not an array of a particular size.
            // Other mods may already have contributed additional belt groups.
            if (customMaterials != null && customMaterials.Length == shapesPerTier &&
                customMeshes != null && customMeshes.Length == shapesPerTier)
            {
                for (int offset = 0; offset + shapesPerTier <= materials.Length; offset += shapesPerTier)
                {
                    bool match = true;
                    for (int i = 0; i < shapesPerTier && match; i++)
                        match = ReferenceEquals(materials[offset + i], customMaterials[i]) && ReferenceEquals(meshes[offset + i], customMeshes[i]);
                    if (match)
                    {
                        customBatchOffset = offset;
                        customBeltId = itemId;
                        return;
                    }
                }
            }

            for (int i = 0; i < shapesPerTier; i++)
            {
                if (materials[sourceBatchOffset + i] == null || meshes[sourceBatchOffset + i] == null)
                {
                    BetterMachinesPlugin.logger.LogWarning("Missing source belt assets; using vanilla belt visuals.");
                    return;
                }
            }

            var newMaterials = new Material[materials.Length + shapesPerTier];
            var newMeshes = new Mesh[meshes.Length + shapesPerTier];
            Array.Copy(materials, newMaterials, materials.Length);
            Array.Copy(meshes, newMeshes, meshes.Length);

            var registeredMaterials = new Material[shapesPerTier];
            var registeredMeshes = new Mesh[shapesPerTier];
            int emissionColor = Shader.PropertyToID("_EmissionColor");
            int uvSpeed = Shader.PropertyToID("_UVSpeed");
            for (int i = 0; i < shapesPerTier; i++)
            {
                var material = Object.Instantiate(materials[sourceBatchOffset + i]);
                material.color = BetterMachinesPlugin.belt4Color;
                material.SetColor(emissionColor, BetterMachinesPlugin.belt4Color);
                material.SetFloat(uvSpeed, beltSpeed);

                registeredMaterials[i] = newMaterials[materials.Length + i] = material;
                registeredMeshes[i] = newMeshes[meshes.Length + i] = Object.Instantiate(meshes[sourceBatchOffset + i]);
            }

            // Publish both arrays only after every asset has been created.
            builtin.beltMat = newMaterials;
            builtin.beltMesh = newMeshes;
            customMaterials = registeredMaterials;
            customMeshes = registeredMeshes;
            customBeltId = itemId;
            customBatchOffset = materials.Length;
            BetterMachinesPlugin.logger.LogDebug($"Registered {shapesPerTier} belt batches at offset {customBatchOffset}.");
        }

        private static int GetBeltBatchCount(int vanillaCount)
        {
            if (customBatchOffset < 0)
                return vanillaCount;

            var builtin = Configs.builtin;
            if (builtin == null || builtin.beltMat == null || builtin.beltMesh == null)
                return vanillaCount;

            // Expand only to the common length of both resource arrays,
            // without reducing the allocation expected by the unmodified game.
            return Math.Max(vanillaCount, Math.Min(builtin.beltMat.Length, builtin.beltMesh.Length));
        }

        private static int GetCustomBatchIndex(int vanillaIndex, BeltComponent belt, EntityData[] entityPool, BeltRenderingBatch[] batches)
        {
            if (customBatchOffset < 0 || shapesPerTier <= 0 || vanillaIndex < 0 ||
                entityPool == null || belt.entityId <= 0 || belt.entityId >= entityPool.Length ||
                entityPool[belt.entityId].protoId != customBeltId)
                return vanillaIndex;

            // Keep the geometry selected by the game and change only the tier.
            int index = customBatchOffset + vanillaIndex % shapesPerTier;
            return batches != null && index < batches.Length ? index : vanillaIndex;
        }

        private static bool TryGetInt(CodeInstruction instruction, out int value)
        {
            if (instruction.opcode == OpCodes.Ldc_I4 || instruction.opcode == OpCodes.Ldc_I4_S)
            {
                value = Convert.ToInt32(instruction.operand);
                return true;
            }

            for (int i = -1; i <= 8; i++)
            {
                if (instruction.LoadsConstant(i))
                {
                    value = i;
                    return true;
                }
            }

            value = 0;
            return false;
        }

        private static int BranchTarget(List<CodeInstruction> code, CodeInstruction branch)
        {
            if (!(branch.operand is Label label))
                return -1;

            return code.FindIndex(instruction => instruction.labels.Contains(label));
        }

        private static CodeInstruction CopyInstruction(CodeInstruction instruction)
        {
            return new CodeInstruction(instruction.opcode, instruction.operand);
        }

        private static void InsertBefore(List<CodeInstruction> code, int index, params CodeInstruction[] inserted)
        {
            inserted[0].labels.AddRange(code[index].labels);
            inserted[0].blocks.AddRange(code[index].blocks);
            code[index].labels.Clear();
            code[index].blocks.Clear();
            code.InsertRange(index, inserted);
        }

        [HarmonyPatch(typeof(CargoTraffic), "AlterBeltRenderer")]
        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> AddColors(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            var code = new List<CodeInstruction>(instructions);
            var speedField = AccessTools.Field(typeof(BeltComponent), nameof(BeltComponent.speed));
            int poolArg = Array.FindIndex(original.GetParameters(), parameter => parameter.ParameterType == typeof(EntityData[])) + 1;
            sourceBatchOffset = -1;
            if (poolArg > 0)
            {
                for (int i = 0; i + 3 < code.Count; i++)
                {
                    if (!code[i].IsLdloc() || !code[i + 1].LoadsField(speedField) ||
                        !TryGetInt(code[i + 2], out _) ||
                        (code[i + 3].opcode != OpCodes.Bne_Un && code[i + 3].opcode != OpCodes.Bne_Un_S))
                        continue;

                    // The last vanilla speed branch adds its tier offset;
                    // both earlier branches jump to the same continuation.
                    int lastTier = BranchTarget(code, code[i + 3]);
                    if (lastTier <= i + 3 || lastTier + 4 >= code.Count ||
                        !code[lastTier].IsLdloc() || !TryGetInt(code[lastTier + 1], out int offset) ||
                        offset < 0 || code[lastTier + 2].opcode != OpCodes.Add || !code[lastTier + 3].IsStloc() ||
                        (code[lastTier - 1].opcode != OpCodes.Br && code[lastTier - 1].opcode != OpCodes.Br_S) ||
                        BranchTarget(code, code[lastTier - 1]) != lastTier + 4)
                        continue;

                    sourceBatchOffset = offset;
                    InsertBefore(code, lastTier + 4,
                        CopyInstruction(code[lastTier]),
                        CopyInstruction(code[i]),
                        new CodeInstruction(OpCodes.Ldarg, (short)poolArg),
                        new CodeInstruction(OpCodes.Ldarg_0),
                        new CodeInstruction(OpCodes.Ldfld, AccessTools.Field(typeof(CargoTraffic), "beltRenderingBatch")),
                        new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(BeltLogic_Patches), nameof(GetCustomBatchIndex))),
                        CopyInstruction(code[lastTier + 3]));
                    return code;
                }
            }

            BetterMachinesPlugin.logger.LogWarning("Belt tier selection pattern not found; using vanilla belt visuals.");
            return code;
        }

        [HarmonyPatch(typeof(CargoTraffic), "Draw")]
        [HarmonyPatch(typeof(CargoTraffic), "ClearStates")]
        [HarmonyPatch(typeof(CargoTraffic), "CreateRenderingBatches")]
        [HarmonyPatch(typeof(CargoTraffic), "DestroyRenderingBatches")]
        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> ColorPatch(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            var code = new List<CodeInstruction>(instructions);
            var batchField = AccessTools.Field(typeof(CargoTraffic), "beltRenderingBatch");
            patchedBatchMethods.Remove(original.Name);
            int limit = -1;
            int loopStart = -1;

            // Locate the actual belt loop instead of replacing all occurrences
            // of a particular number (other loops may use the same constant).
            for (int i = 2; i < code.Count; i++)
            {
                if ((code[i].opcode != OpCodes.Blt && code[i].opcode != OpCodes.Blt_S) ||
                    !code[i - 2].IsLdloc() || !TryGetInt(code[i - 1], out _))
                    continue;

                int start = BranchTarget(code, code[i]);
                if (start < 0 || start >= i - 2 ||
                    !code.GetRange(start, i - start).Exists(instruction => instruction.LoadsField(batchField)))
                    continue;

                if (limit >= 0)
                {
                    BetterMachinesPlugin.logger.LogWarning($"Ambiguous belt batch loop in {original.Name}; leaving it unchanged.");
                    return code;
                }

                limit = i - 1;
                loopStart = start;
            }

            if (limit < 0)
            {
                BetterMachinesPlugin.logger.LogWarning($"Belt batch loop not found in {original.Name}; leaving it unchanged.");
                return code;
            }

            bool creating = original.Name == "CreateRenderingBatches";
            int allocation = -1;
            if (creating)
            {
                shapesPerTier = 0;
                for (int i = 1; i < loopStart; i++)
                {
                    if (code[i].opcode == OpCodes.Newarr && Equals(code[i].operand, typeof(BeltRenderingBatch)) &&
                        i + 1 < code.Count && code[i + 1].StoresField(batchField))
                    {
                        allocation = i;
                        break;
                    }
                }

                // Geometry variants are determined by the modulo in the
                // game's belt batch construction loop, not a mod constant.
                for (int i = loopStart + 2; i < limit; i++)
                {
                    if (code[i].opcode == OpCodes.Rem && code[i - 2].IsLdloc() &&
                        TryGetInt(code[i - 1], out int variants) && variants > 0)
                    {
                        shapesPerTier = variants;
                        break;
                    }
                }

                if (allocation < 0 || shapesPerTier <= 0)
                {
                    BetterMachinesPlugin.logger.LogWarning("Belt batch allocation or geometry pattern not found; leaving it unchanged.");
                    return code;
                }
            }

            // Render/update/destroy exactly the batches that were allocated.
            InsertBefore(code, limit,
                new CodeInstruction(OpCodes.Ldarg_0),
                new CodeInstruction(OpCodes.Ldfld, batchField),
                new CodeInstruction(OpCodes.Ldlen),
                new CodeInstruction(OpCodes.Conv_I4));
            code.RemoveAt(limit + 4);

            if (creating)
            {
                InsertBefore(code, allocation,
                    new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(BeltLogic_Patches), nameof(GetBeltBatchCount))));
            }

            patchedBatchMethods.Add(original.Name);
            return code;
        }

        [HarmonyPatch(typeof(ConnGizmoRenderer), "AddBlueprintBeltMajorPoint")]
        [HarmonyPatch(typeof(ConnGizmoRenderer), "AddBlueprintBeltPoint")]
        [HarmonyPatch(typeof(ConnGizmoRenderer), "AddBlueprintBeltConn")]
        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> GizmoColor(IEnumerable<CodeInstruction> instructions)
        {
            CodeMatcher matcher = new CodeMatcher(instructions)
                .MatchForward(false,
                    new CodeMatch(OpCodes.Ldloca_S),
                    new CodeMatch(OpCodes.Initobj, typeof(ConnGizmoObj)));

            object arg = matcher.Operand;

            matcher.MatchForward(false,
                    new CodeMatch(OpCodes.Ldarg_0)
                ).Advance(1)
                .InsertAndAdvance(new CodeInstruction(OpCodes.Ldloca_S, arg))
                .InsertAndAdvance(Transpilers.EmitDelegate<RefAction<ConnGizmoObj>>((ref ConnGizmoObj obj) =>
                {
                    if (obj.color == 12)
                    {
                        obj.color = 6;
                    }
                }));

            return matcher.InstructionEnumeration();
        }

        [HarmonyPatch(typeof(ConnGizmoRenderer), "Update")]
        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> GizmoColorUpdate(IEnumerable<CodeInstruction> instructions)
        {
            CodeMatcher matcher = new CodeMatcher(instructions)
                .MatchForward(false,
                    new CodeMatch(OpCodes.Ldloca_S),
                    new CodeMatch(OpCodes.Initobj, typeof(ConnGizmoObj)));

            if (!matcher.IsValid)
            {
                BetterMachinesPlugin.logger.LogWarning("Prebuild belt gizmo object pattern not found.");
                return matcher.InstructionEnumeration();
            }

            var gizmoLocal = CopyInstruction(matcher.Instruction);

            matcher.MatchForward(false,
                    new CodeMatch(OpCodes.Ldfld, AccessTools.Field(typeof(PrefabDesc), nameof(PrefabDesc.beltSpeed))),
                    new CodeMatch(OpCodes.Stloc_S));

            if (!matcher.IsValid)
            {
                BetterMachinesPlugin.logger.LogWarning("Prebuild belt gizmo speed pattern not found.");
                return matcher.InstructionEnumeration();
            }

            object speedLocal = matcher.Advance(1).Operand;

            matcher.MatchForward(false,
                    new CodeMatch(OpCodes.Ldarg_0),
                    new CodeMatch(OpCodes.Ldfld, AccessTools.Field(typeof(ConnGizmoRenderer), nameof(ConnGizmoRenderer.factory))),
                    new CodeMatch(instruction => instruction.IsLdloc()),
                    new CodeMatch(OpCodes.Neg))
                .Advance(1);

            if (!matcher.IsValid)
            {
                BetterMachinesPlugin.logger.LogWarning("Prebuild belt gizmo connection pattern not found.");
                return matcher.InstructionEnumeration();
            }

            matcher.InsertAndAdvance(new CodeInstruction(OpCodes.Ldloc_S, speedLocal))
                .InsertAndAdvance(gizmoLocal)
                .InsertAndAdvance(Transpilers.EmitDelegate<RefAction<int, ConnGizmoObj>>((int speed, ref ConnGizmoObj renderer) =>
                {
                    if (speed == 12 && renderer.color == 3)
                    {
                        renderer.color = 6;
                    }
                }));

            return matcher.InstructionEnumeration();
        }

        [HarmonyPatch(typeof(Configs), "Awake")]
        [HarmonyPostfix]
        public static void ChangeMats()
        {
            Configs.builtin.solidGizmoMats[0] = Object.Instantiate(BetterMachinesPlugin.gizmoMat);
            Configs.builtin.solidGizmoMats[1] = Object.Instantiate(BetterMachinesPlugin.gizmoMat);
            Configs.builtin.solidGizmoMats[2] = Object.Instantiate(BetterMachinesPlugin.gizmoLineMat);

            Configs.builtin.solidGizmoMats[5] = Object.Instantiate(BetterMachinesPlugin.gizmoMat);
            Configs.builtin.solidGizmoMats[6] = Object.Instantiate(BetterMachinesPlugin.gizmoLineMat);
            Configs.builtin.solidGizmoMats[7] = Object.Instantiate(BetterMachinesPlugin.gizmoMat);
        }

        [HarmonyPatch(typeof(CargoTraffic), "SetBeltSelected")]
        [HarmonyPrefix]
        public static bool SetBeltSelected(CargoTraffic __instance, int beltId)
        {
            int speed = __instance.beltPool[beltId].speed;
            if (speed == 12)
            {
                speed = 5;
            }

            __instance.SetBeltState(beltId, speed);
            return false;
        }

        #endregion


        #region Speed bug fix

        [HarmonyPatch(typeof(CargoPath), "InsertChunk")]
        [HarmonyPrefix]
        public static void FixSpeedBugFast(ref int speed)
        {
            speed = Math.Min(10, speed);
        }

        [HarmonyPatch(typeof(CargoPath), "Import")]
        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> CargoPathPatchFast(IEnumerable<CodeInstruction> instructions)
        {
            CodeMatcher matcher = new CodeMatcher(instructions)
                .MatchForward(true,
                    new CodeMatch(OpCodes.Ldfld, AccessTools.Field(typeof(CargoPath), nameof(CargoPath.chunks))),
                    new CodeMatch(x => x.IsLdloc()),
                    new CodeMatch(OpCodes.Ldc_I4_3),
                    new CodeMatch(OpCodes.Mul),
                    new CodeMatch(OpCodes.Ldc_I4_2),
                    new CodeMatch(OpCodes.Add),
                    new CodeMatch(x => x.IsLdarg()),
                    new CodeMatch(OpCodes.Callvirt)
                )

                .Advance(1)
                .InsertAndAdvance(Transpilers.EmitDelegate<Func<int, int>>(speed => Math.Min(10, speed)));

            return matcher.InstructionEnumeration();
        }

        #endregion
    }
}