using Arbor;
using NUnit.Framework;
using System.Linq;
using Assert = NUnit.Framework.Assert;

namespace ArborTest
{
    [TestFixture]
    public partial class CompositeRecord : Base
    {
        // A composite of its own, built on a stock one and recording a field beside what the stock one records.
        public partial class TaggedSequence : Arbor.Sequence
        {
            public string tag;

            private TaggedSequence() : base(null) { }  // exists just for Dec, leaving the children for it to fill
            public TaggedSequence(string tag, params Node[] children) : base(children)
            {
                this.tag = tag;
            }

            public override void Record(Dec.Recorder recorder)
            {
                base.Record(recorder);
                recorder.Record(ref tag, nameof(tag));
            }
        }

        // Node.Record is virtual, so a subclass of a stock composite records its own fields after the composite's children, and Dec, calling through Dec.IRecordable, reaches both.
        [Test]
        public void Record_CompositeSubclass_RecordsBothLayers()
        {
            var written = Dec.Recorder.Write<Node>(new TaggedSequence("hello", new BlackboardLabel.WriteNode(BlackboardParameter<int>.Tree("height"), 10)));
            Assert.That(written, Does.Contain("<children"));
            Assert.That(written, Does.Contain("<tag>hello</tag>"));

            var root = Dec.Recorder.Read<Node>(written);
            Assert.IsInstanceOf<TaggedSequence>(root);
            Assert.AreEqual("hello", ((TaggedSequence)root).tag);
            BlackboardLabel.Build(("Test", root));

            var state = new Arbor.State(Dec.Database<Arbor.TreeDec>.Get("Test"));
            state.Update();
            using (new Arbor.State.Scope(state))
            {
                Assert.AreEqual(10, state.Blackboard().GetAll_Debug().Single().Value);
            }
        }

        // The stock composites record their children and nothing of Node's own bookkeeping, so a recorded tree builds and runs like one built in code.
        [Test]
        public void Record_Composite_KeepsChildren([Values] bool select)
        {
            var first = new BlackboardLabel.WriteNode(BlackboardParameter<int>.Tree("height"), 10);
            var second = new BlackboardLabel.WriteNode(BlackboardParameter<int>.Tree("height"), 20);
            Node composite = select ? new Arbor.Select(first, second) : new Arbor.Sequence(first, second);

            var written = Dec.Recorder.Write(composite);
            Assert.That(written, Does.Not.Contain("nodeIndex"));

            var root = Dec.Recorder.Read<Node>(written);
            Assert.AreEqual(composite.GetType(), root.GetType());
            BlackboardLabel.Build(("Test", root));

            var state = new Arbor.State(Dec.Database<Arbor.TreeDec>.Get("Test"));
            state.Update();
            using (new Arbor.State.Scope(state))
            {
                // read back as bare labels, the two children share one parameter; a Select stops at the first child to succeed, a Sequence runs them all
                Assert.AreEqual(select ? 10 : 20, state.Blackboard().GetAll_Debug().Single().Value);
            }
        }

        // Children are shared references, so one node under two parents reads back as one node, which the build refuses rather than building two copies.
        [Test]
        public void Record_SharedChild_StaysOneNode()
        {
            var child = new BlackboardLabel.WriteNode(BlackboardParameter<int>.Tree("height"), 10);
            var root = Dec.Recorder.Read<Arbor.Sequence>(Dec.Recorder.Write(new Arbor.Sequence(new Arbor.Sequence(child), new Arbor.Select(child))));

            ExpectErrors(() => BlackboardLabel.Build(("Test", root)));
        }
    }
}
