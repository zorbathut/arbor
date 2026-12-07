
namespace Arbor
{
    [Dec.CloneStructPiecewise]
    internal struct BlackboardIdentifier
    {
        // Zero for a parameter known only by its label, which TreeDec.BlackboardResolve turns into its tree's parameter of that label when the tree is built.
        public ulong uid;

        // Null or empty for a constant, which is no identifier at all.
        public string label;
    }

    internal static class BlackboardStatics
    {
        internal static ulong s_uid = 0;    // always interlocked
    }

    // A blackboard variable declared somewhere other than in code, which a parameter names by reference (BlackboardParameter<T>.Item) rather than by label. Its tree reads its label as it builds, so whatever declares it may rename it until then, and every parameter naming it follows. Partial, so a project compiling Arbor alongside its own code can give every key a base of its own.
    public partial interface IBlackboardKey
    {
        string Label { get; }
    }

    // A key to a variable of one type, so a parameter of another type can't name it.
    public interface IBlackboardKey<T> : IBlackboardKey
    {
    }

    [Dec.CloneStructPiecewise]
    public struct BlackboardParameter<T> : Dec.IRecordable
    {
        internal BlackboardIdentifier identifier;
        internal T constant;

        // The variable this parameter names, until its tree resolves it (TreeDec.BlackboardResolve) into the variable's label and drops it, so a built tree, its State and a save never hold one.
        internal IBlackboardKey<T> item;

        // The labels a recorded parameter's definition form uses, for anything that walks its recorded positions.
        public const string ItemLabel = nameof(item);
        public const string KeyLabel = "key";
        public const string ConstantLabel = nameof(constant);

        public static BlackboardParameter<T> Tree(string id)
        {
            // an empty label is how a constant looks, so it can't name a parameter
            if (string.IsNullOrEmpty(id))
            {
                Dbg.Err("Attempted to create a blackboard parameter with an empty label; it would be a constant");
                return default;
            }

            return new BlackboardParameter<T> { identifier = new BlackboardIdentifier{ uid = System.Threading.Interlocked.Increment(ref BlackboardStatics.s_uid), label = id } };
        }

        public static BlackboardParameter<T> Constant(T initial)
        {
            return new BlackboardParameter<T> { constant = initial };
        }

        // The parameter of a declared variable, known by its key until its tree resolves it.
        public static BlackboardParameter<T> Item(IBlackboardKey<T> key)
        {
            if (key == null)
            {
                Dbg.Err("Attempted to create a blackboard parameter from a null key; it would be a constant");
                return default;
            }

            return new BlackboardParameter<T> { item = key };
        }

        // The label naming the parameter: its variable's as it stands, for one still naming a key. Null for a constant.
        public string Label
        {
            get { return item != null ? item.Label : identifier.label; }
        }

        public T Get()
        {
            if (IsConstant())
            {
                return constant;
            }

            if (!IsResolved())
            {
                Dbg.Err($"Attempted to read blackboard parameter `{this}` before it was resolved; it must belong to a node of a built tree");
                return default;
            }

            return State.Current.Value.BlackboardGet<T>(this);
        }

        public void Set(T value)
        {
            if (IsConstant())
            {
                Dbg.Err("Attempted to set a constant blackboard parameter");
                return;
            }

            if (!IsResolved())
            {
                Dbg.Err($"Attempted to set blackboard parameter `{this}` before it was resolved; it must belong to a node of a built tree");
                return;
            }

            State.Current.Value.BlackboardSet<T>(this, value);
        }

        public bool IsConstant()
        {
            return string.IsNullOrEmpty(identifier.label) && item == null;
        }

        internal bool IsResolved()
        {
            return identifier.uid != 0;
        }

        // Two forms. Within a built tree's State, such as a Worker's local in a save, the parameter is that tree's registration index, which the State's signatures vouch for on load. Anywhere else it's a tree's definition: the variable it names, as a shared reference to its key; or the label that names it; or the constant while there is neither. The uid is never recorded, since it comes from a process-wide counter; a parameter read back by key or label is known by it alone until its tree resolves it (TreeDec.BlackboardResolve), so one label names one parameter of each tree that reads it. Positions that come and go follow the ones that stay put.
        public void Record(Dec.Recorder recorder)
        {
            var tree = State.Current.Value?.tree;

            if (recorder.Mode == Dec.Recorder.Direction.Write)
            {
                // a tree still building has no signature to vouch for its indices
                if (!IsConstant() && tree != null && tree.signature != 0 && tree.blackboardLocalIdLookup.TryGetValue(identifier.uid, out int index))
                {
                    recorder.Record(ref index, "index");
                    return;
                }

                // A definition outside any State writes its item position even when it names no variable, so a walk of its recorded positions (Dec.Reflection.Enumerate) finds where one would go. Within a State a parameter has no item, if it ever had one, and writes none, so a save holds no key.
                if (tree == null || item != null)
                {
                    recorder.Shared().Record(ref item, ItemLabel);
                }
                // a constant writes no label, where it once wrote a null one; the read below takes either
                if (item == null && !string.IsNullOrEmpty(identifier.label))
                {
                    recorder.Record(ref identifier.label, KeyLabel);
                }
                if (IsConstant())
                {
                    recorder.Record(ref constant, ConstantLabel);
                }
                return;
            }

            // Dec reads into the value already there, which a field initializer may have filled; the record is the whole parameter, so an item or key it leaves out makes a constant rather than keeping the initializer's.
            identifier = default;
            item = null;

            int? savedIndex = null;
            recorder.Record(ref savedIndex, "index");
            if (savedIndex.HasValue)
            {
                if (tree == null || savedIndex.Value < 0 || savedIndex.Value >= tree.blackboardRegistrations.Count)
                {
                    Dbg.Err($"Blackboard parameter index {savedIndex.Value} doesn't name a parameter of {(tree == null ? "any tree; it must be read within its State" : tree.ToString())}");
                    return;
                }

                var registration = tree.blackboardRegistrations[savedIndex.Value];
                if (registration.type != typeof(T))
                {
                    Dbg.Err($"Blackboard parameter index {savedIndex.Value} of {tree} is {registration.type}, but is read as {typeof(T)}");
                    return;
                }

                identifier = registration.id;
                return;
            }

            recorder.Shared().Record(ref item, ItemLabel);
            recorder.Record(ref identifier.label, KeyLabel);
            recorder.Record(ref constant, ConstantLabel);
        }

        public override string ToString()
        {
            if (!IsConstant())
            {
                return $"[{Label}]";
            }
            else
            {
                return $"[Constant:{constant}]";
            }
        }
    }
}
