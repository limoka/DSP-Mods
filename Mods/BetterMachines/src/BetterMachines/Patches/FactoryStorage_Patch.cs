using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace FasterMachines
{
    [HarmonyPatch]
    public static class FactoryStorage_Patch
    {
        // Since DSP 0.10.33 storage and liquid tank ticks are separate.
        // Adjust the value just before it is written to AnimData.time; do not
        // change the tank simulation or run the correction a second time.
        [HarmonyPatch(typeof(FactoryStorage), nameof(FactoryStorage.GameTickTank))]
        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> ChangeFunction(IEnumerable<CodeInstruction> instructions)
        {
            var capacityField = AccessTools.Field(typeof(TankComponent), nameof(TankComponent.fluidCapacity));
            var tankPoolField = AccessTools.Field(typeof(FactoryStorage), nameof(FactoryStorage.tankPool));
            var timeField = AccessTools.Field(typeof(AnimData), nameof(AnimData.time));

            var matcher = new CodeMatcher(instructions).MatchForward(false,
                new CodeMatch(OpCodes.Ldarg_0),
                new CodeMatch(OpCodes.Ldfld, tankPoolField),
                new CodeMatch(instruction => instruction.IsLdloc()),
                new CodeMatch(OpCodes.Ldelema, typeof(TankComponent)),
                new CodeMatch(OpCodes.Ldfld, capacityField),
                new CodeMatch(OpCodes.Conv_R4),
                new CodeMatch(OpCodes.Div),
                new CodeMatch(OpCodes.Stfld, timeField));

            if (!matcher.IsValid)
            {
                BetterMachinesPlugin.logger.LogWarning("Tank fill animation pattern not found; leaving the original animation intact.");
                return matcher.InstructionEnumeration();
            }

            var tankIndex = new CodeInstruction(matcher.Advance(2).Instruction.opcode, matcher.Instruction.operand);
            matcher.Advance(5).InsertAndAdvance(
                new CodeInstruction(OpCodes.Ldarg_0),
                new CodeInstruction(OpCodes.Ldfld, tankPoolField),
                tankIndex,
                new CodeInstruction(OpCodes.Ldelema, typeof(TankComponent)),
                new CodeInstruction(OpCodes.Ldfld, capacityField),
                Transpilers.EmitDelegate<Func<float, int, float>>((fill, capacity) => capacity > 11000 ? InverseFunction(fill) : fill));

            return matcher.InstructionEnumeration();
        }

        private static float InverseFunction(float x)
        {
            // Inverse function to 2 * x^3 + -3.15 * x^2 + 1.76 * x (approx) running inside glass shader.
            float a = 149121 / 32000f - 27 / 2f * x;
            float b = Mathf.Pow(-27 / 4f * x + Mathf.Sqrt(a * a + 132651 / 8192000f) / 2f + 149121 / 64000f, 1.0f / 3.0f);
            float c = -b / 3f + 21 / 40f + 13.5f / 320f / b;

            if (c > 0.9999f)
            {
                return 0.1466f + x;
            }

            return c;
        }
    }
}