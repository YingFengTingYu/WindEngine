using Mono.Cecil;
using Mono.Cecil.Cil;

// Keep the CLR's actual managed pointers on the woven caller's stack. The dispatch
// chain and original bridge share typed fields until the woven caller writes back.
internal sealed class HookReferenceWriter
{
    private sealed record Slot(ParameterDefinition Parameter, TypeReference Element, GenericInstanceType Type,
        MethodReference Constructor, FieldReference Value);

    private readonly Slot[] slots;

    internal HookReferenceWriter(MethodDefinition method, ModuleDefinition runtime)
    {
        slots = method.Parameters.Where(p => p.ParameterType is ByReferenceType)
            .OrderBy(p => p.IsOut).Select(CreateSlot).ToArray();

        Slot CreateSlot(ParameterDefinition parameter)
        {
            var openType = method.Module.ImportReference(runtime.GetType("WindEngine.Mod.ModHookSlot`1"));
            var element = ((ByReferenceType)parameter.ParameterType).ElementType;
            var closed = new GenericInstanceType(openType);
            closed.GenericArguments.Add(element);
            var ctor = new MethodReference(".ctor", method.Module.TypeSystem.Void, closed) { HasThis = true };
            var field = new FieldReference("Value", openType.GenericParameters[0], closed);
            return new Slot(parameter, element, closed, ctor, field);
        }
    }

    internal bool HasReferences => slots.Length != 0;

    internal void FillSlots(Action<Instruction> emit, VariableDefinition arguments)
    {
        for (int i = 0; i < slots.Length; i++)
        {
            var slot = slots[i];
            var store = Instruction.Create(OpCodes.Stelem_Ref);
            emit(Instruction.Create(OpCodes.Ldloc, arguments));
            emit(Instruction.Create(OpCodes.Ldc_I4, slot.Parameter.Index));
            // Put ref inputs first so a ref/out alias inherits the ref input,
            // including when the out parameter occurs first in the signature.
            for (int j = 0; j < i; j++)
            {
                var previous = slots[j];
                if (slot.Element.MetadataType != previous.Element.MetadataType)
                {
                    continue;
                }

                var distinct = Instruction.Create(OpCodes.Nop);
                emit(Instruction.Create(OpCodes.Ldarg, slot.Parameter));
                emit(Instruction.Create(OpCodes.Ldarg, previous.Parameter));
                emit(Instruction.Create(OpCodes.Bne_Un, distinct));
                emit(Instruction.Create(OpCodes.Ldloc, arguments));
                emit(Instruction.Create(OpCodes.Ldc_I4, previous.Parameter.Index));
                emit(Instruction.Create(OpCodes.Ldelem_Ref));
                emit(Instruction.Create(OpCodes.Br, store));
                emit(distinct);
            }

            emit(Instruction.Create(OpCodes.Newobj, slot.Constructor));
            if (!slot.Parameter.IsOut)
            {
                emit(Instruction.Create(OpCodes.Dup));
                emit(Instruction.Create(OpCodes.Ldarg, slot.Parameter));
                emit(Instruction.Create(OpCodes.Ldobj, slot.Element));
                emit(Instruction.Create(OpCodes.Stfld, slot.Value));
            }
            emit(store);
        }
    }

    internal void LoadAddress(ILProcessor il, ParameterDefinition parameter)
    {
        var slot = slots.Single(x => x.Parameter == parameter);
        il.Emit(OpCodes.Castclass, slot.Type);
        il.Emit(OpCodes.Ldflda, slot.Value);
    }

    internal void CopyBack(Action<Instruction> emit, VariableDefinition arguments)
    {
        foreach (var slot in slots)
        {
            emit(Instruction.Create(OpCodes.Ldarg, slot.Parameter));
            emit(Instruction.Create(OpCodes.Ldloc, arguments));
            emit(Instruction.Create(OpCodes.Ldc_I4, slot.Parameter.Index));
            emit(Instruction.Create(OpCodes.Ldelem_Ref));
            emit(Instruction.Create(OpCodes.Castclass, slot.Type));
            emit(Instruction.Create(OpCodes.Ldfld, slot.Value));
            emit(Instruction.Create(OpCodes.Stobj, slot.Element));
        }
    }
}
