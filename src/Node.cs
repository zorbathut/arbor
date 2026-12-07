using System.Collections.Generic;
using Dec;

namespace Arbor
{
    public enum Result
    {
        Success,
        Working,
        Failure,
    }

    public abstract partial class Node
    {
        internal Dictionary<Arbor.BaseEventDec, List<System.Delegate>> eventActions;
        internal Dictionary<Arbor.BasePropertyDec, object> properties;

        /// <summary>
        /// Debug name for this node. Returns the explicitly set name, or null if none was set.
        /// </summary>
        public string Name { internal set; get; }

        private bool initted;
        internal int nodeIndex = -1;

        internal static bool initRunning = false;

        public void Init(TreeDec treeDec, List<Node> nodeList)
        {
            if (!initRunning)
            {
                Dbg.Err("Init must be called from within a full tree init; individual nodes cannot be initted independently!");
                return;
            }

            if (initted)
            {
                Dbg.Err("Initted multiple times");
            }

            // add to the node list
            Assert.AreEqual(-1, nodeIndex);
            nodeIndex = nodeList.Count;
            nodeList.Add(this);

            InitSelf();
            InitFields(treeDec, nodeList);

            initted = true;
        }

        public Result Update()
        {
            if (!initted)
            {
                Dbg.Err("Not initted");
            }

            var state = State.Current.Value;
            state.stack.Add(this);

            // get it in the tree in the right order
            int activeIndex = state.active.Count;
            state.active.Add(nodeIndex);

            ref var currentWorker = ref state.nodeEntries[nodeIndex].enumerator;
            bool moved;
            try
            {
                if (currentWorker == null)
                {
                    currentWorker = Worker().GetEnumerator();
                }

                moved = currentWorker.MoveNext();
            }
            catch (System.Exception e)
            {
                Dbg.Ex(e);
                moved = false;
            }
            state.stack.RemoveAt(state.stack.Count - 1);

            if (!moved)
            {
                Dbg.Err("Worker didn't exit properly, assuming failure");
                try
                {
                    Reset();
                }
                catch (System.Exception e)
                {
                    Dbg.Ex(e);
                }

                state.active[activeIndex] = -1; // nope, not active anymore
                state.nodeEntries[nodeIndex].debugState = DebugNodeState.Failure;
                state.nodeEntries[nodeIndex].debugFrame = state.debugCurrentFrame;
                return Result.Failure;
            }

            var result = currentWorker.Current;
            if (result != Result.Working)
            {
                // we done now
                try
                {
                    Reset();
                }
                catch (System.Exception e)
                {
                    Dbg.Ex(e);
                }
                state.active[activeIndex] = -1; // nope, not active anymore
                state.nodeEntries[nodeIndex].debugState = result == Result.Success
                    ? DebugNodeState.Success
                    : DebugNodeState.Failure;
                state.nodeEntries[nodeIndex].debugFrame = state.debugCurrentFrame;
            }

            return result;
        }

        internal void EventAttach_Internal(Arbor.BaseEventDec eve, System.Delegate deleg)
        {
            if (eventActions == null)
            {
                eventActions = new Dictionary<Arbor.BaseEventDec, List<System.Delegate>>();
            }

            if (!eventActions.TryGetValue(eve, out var actions))
            {
                actions = new List<System.Delegate>();
                eventActions[eve] = actions;
            }

            actions.Add(deleg);
        }

        internal void PropertyAttach_Internal(Arbor.BasePropertyDec eve, object data)
        {
            if (properties == null)
            {
                properties = new Dictionary<Arbor.BasePropertyDec, object>();
            }

            properties[eve] = data;
        }

        public abstract IEnumerable<Result> Worker();

        public virtual void Reset()
        {
            var state = State.Current.Value;
            ref var currentWorker = ref state.nodeEntries[nodeIndex].enumerator;

            // already done, stop recursiving
            if (currentWorker == null)
            {
                return;
            }

            // Mark as terminated since we're being reset mid-execution
            state.nodeEntries[nodeIndex].debugState = DebugNodeState.Terminated;
            state.nodeEntries[nodeIndex].debugFrame = state.debugCurrentFrame;

            currentWorker.Dispose();
            currentWorker = null;
            ResetFields();
        }

        // Setup that depends on the node's final fields, run once as the node joins its tree, whichever way the node was built: by a constructor, or by a recorder read that fills its fields after a parameterless constructor has already run. It runs before InitFields, so a child it fills in (a default for one a document left out) joins the tree with the rest; its children haven't joined yet and its own blackboard parameters aren't registered, so it may look at their fields, and ask a parameter IsConstant(), but nothing their own InitSelf sets up, and no parameter's value.
        protected virtual void InitSelf() { }

        public virtual void InitFields(TreeDec treeDec, List<Node> nodeList) { }
        public virtual void ResetFields() { }

        // What every recordable node records whatever its type, ahead of its own; a node that implements Dec.IRecordable overrides this and calls it first. Node itself is not IRecordable, so this makes no node recordable that wasn't. Arbor records nothing here of its own: RecordExtension is for a project compiling Arbor alongside its own code, whose partial Node may hold data of its own on every node, the stock composites included.
        public virtual void Record(Dec.Recorder recorder)
        {
            RecordExtension(recorder);
        }

        partial void RecordExtension(Dec.Recorder recorder);
    }
}
