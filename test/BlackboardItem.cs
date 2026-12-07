using Arbor;
using NUnit.Framework;
using System.Collections.Generic;
using System.Linq;
using Assert = NUnit.Framework.Assert;

namespace ArborTest
{
    // A blackboard parameter can name a variable declared outside code by reference to its key, rather than by label: the variable's label is read as the tree builds, so a rename of the variable carries every parameter naming it along, and from there on the parameter is exactly one read back by that label.
    [TestFixture]
    [Dec.RecorderEnumerator.RecordableClosures]
    public partial class BlackboardItem : Base
    {
        public class Variable<T> : IBlackboardKey<T>, Dec.IRecordable
        {
            public string label;

            public string Label
            {
                get { return label; }
            }

            private Variable() { }  // exists just for Dec
            public Variable(string label)
            {
                this.label = label;
            }

            public void Record(Dec.Recorder recorder)
            {
                recorder.Record(ref label, nameof(label));
            }
        }

        // Copies one parameter into another, holding the source in a Worker local across a yield, so a save of its State records the local.
        public partial class CopyNode : Node, Dec.IRecordable
        {
            public BlackboardParameter<int> SourceId;
            public BlackboardParameter<int> TargetId;

            private CopyNode() { }  // exists just for Dec
            public CopyNode(BlackboardParameter<int> source, BlackboardParameter<int> target)
            {
                SourceId = source;
                TargetId = target;
            }

            public override void Record(Dec.Recorder recorder)
            {
                base.Record(recorder);
                recorder.Record(ref SourceId, "source");
                recorder.Record(ref TargetId, "target");
            }

            [Dec.RecorderEnumerator.RecordableEnumerable]
            public override IEnumerable<Result> Worker()
            {
                var source = SourceId;
                yield return Result.Working;
                Target = source.Get();
                yield return Result.Success;
            }
        }

        private static T RoundTrip<T>(T node)
        {
            return Dec.Recorder.Read<T>(Dec.Recorder.Write(node));
        }

        // A parameter known by its label alone, as a recorder reads one back.
        private static BlackboardParameter<int> ByLabel(string label)
        {
            return RoundTrip(Write(BlackboardParameter<int>.Tree(label), 0)).ValueId;
        }

        private static BlackboardLabel.WriteNode Write(BlackboardParameter<int> value, int amount)
        {
            return new BlackboardLabel.WriteNode(value, amount);
        }

        [Test]
        public void Record_Item_WritesItemOnly()
        {
            var written = Dec.Recorder.Write(Write(BlackboardParameter<int>.Item(new Variable<int>("height")), 10));
            Assert.That(written, Does.Contain("<label>height</label>"));
            Assert.That(written, Does.Not.Contain("<key>"));
            Assert.That(written, Does.Not.Contain("<constant>"));
        }

        // A definition writes its item position whether or not it names a variable, so a walk of its recorded positions finds the place a key goes in every form.
        [Test]
        public void Record_Definition_HasItemPositionInEveryForm([Values("item", "label", "constant")] string form)
        {
            var parameter = form == "item" ? BlackboardParameter<int>.Item(new Variable<int>("height")) : form == "label" ? BlackboardParameter<int>.Tree("height") : BlackboardParameter<int>.Constant(3);
            var value = Dec.Reflection.Enumerate(Write(parameter, 10)).Children.Single(child => child.Label == "value");

            var item = value.Children.Single(child => child.Label == BlackboardParameter<int>.ItemLabel);
            Assert.AreEqual(typeof(IBlackboardKey<int>), item.DeclaredType);
            Assert.AreEqual(form == "item", item.Value != null);
        }

        // Nodes naming one variable read back naming one key, since the key is a shared reference.
        [Test]
        public void Record_RoundTrip_KeepsOneKey()
        {
            var height = new Variable<int>("height");
            var root = RoundTrip(new Arbor.Sequence(Write(BlackboardParameter<int>.Item(height), 10), Write(BlackboardParameter<int>.Item(height), 20)));

            var children = (Node[])typeof(Arbor.Sequence).GetField("m_children", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(root);
            var first = ((BlackboardLabel.WriteNode)children[0]).ValueId;
            var second = ((BlackboardLabel.WriteNode)children[1]).ValueId;

            Assert.IsNotNull(first.item);
            Assert.AreNotSame(height, first.item);
            Assert.AreSame(first.item, second.item);
            Assert.AreEqual("height", first.Label);
            Assert.IsFalse(first.IsConstant());
            Assert.IsFalse(first.IsResolved());
        }

        // The record of a parameter by label, written before parameters could name a variable, still reads.
        [Test]
        public void Record_ReadLabelWithoutItem_KeepsLabel()
        {
            var parameter = Dec.Recorder.Read<BlackboardLabel.WriteNode>("<Record><recordFormatVersion>1</recordFormatVersion><data><value><key>height</key></value><amount>10</amount></data></Record>").ValueId;
            Assert.IsNull(parameter.item);
            Assert.AreEqual("height", parameter.Label);
            Assert.IsFalse(parameter.IsResolved());
        }

        // Mints its parameter as a variable's in a field initializer, which a read lands on top of.
        public partial class InitializedNode : Node, Dec.IRecordable
        {
            public BlackboardParameter<int> ValueId = BlackboardParameter<int>.Item(new Variable<int>("initializer"));

            public override void Record(Dec.Recorder recorder)
            {
                base.Record(recorder);
                recorder.Record(ref ValueId, "value");
            }

            public override IEnumerable<Result> Worker()
            {
                yield return Result.Success;
            }
        }

        // The record is the whole parameter, so one that gives only a constant or a label drops the variable the field initializer named.
        [Test]
        public void Record_ReadOverInitializer_TakesTheRecord()
        {
            var constant = Dec.Recorder.Read<InitializedNode>("<Record><recordFormatVersion>1</recordFormatVersion><data><value><constant>3</constant></value></data></Record>").ValueId;
            Assert.IsNull(constant.item);
            Assert.IsTrue(constant.IsConstant());
            Assert.AreEqual(3, constant.Get());

            var keyed = Dec.Recorder.Read<InitializedNode>("<Record><recordFormatVersion>1</recordFormatVersion><data><value><key>height</key></value></data></Record>").ValueId;
            Assert.IsNull(keyed.item);
            Assert.AreEqual("[height]", keyed.ToString());
        }

        // The label is the variable's as the tree builds, not as the parameter was made, and the built tree holds no key.
        [Test]
        public void Resolve_TakesLabelAtBuild()
        {
            var variable = new Variable<int>("before");
            var node = Write(BlackboardParameter<int>.Item(variable), 10);
            Assert.AreEqual("[before]", node.ValueId.ToString());

            variable.label = "after";
            Assert.AreEqual("[after]", node.ValueId.ToString());
            BlackboardLabel.Build(("Test", node));

            Assert.IsNull(node.ValueId.item);
            Assert.IsTrue(node.ValueId.IsResolved());
            Assert.AreEqual("after", node.ValueId.Label);

            // the variable is out of the tree's reach once it's built
            variable.label = "later";
            Assert.AreEqual("after", node.ValueId.Label);

            var state = new Arbor.State(Dec.Database<Arbor.TreeDec>.Get("Test"));
            state.Update();
            using (new Arbor.State.Scope(state))
            {
                Assert.AreEqual(new[] { "after" }, state.Blackboard().GetAll_Debug().Select(pair => pair.Key).ToArray());
                Assert.AreEqual(10, node.ValueId.Get());
            }
        }

        // Whichever way they name it, nodes naming one label share one parameter of the tree: one key, two keys of one label, or a bare label.
        [Test]
        public void Resolve_SameLabel_SharesOneParameter([Values] CloneBehavior cloneBehavior)
        {
            var height = new Variable<int>("height");
            var viaKey = Write(BlackboardParameter<int>.Item(height), 10);
            var viaSameKey = Write(BlackboardParameter<int>.Item(height), 20);
            var viaOtherKey = Write(BlackboardParameter<int>.Item(new Variable<int>("height")), 30);
            var viaLabel = new CopyNode(ByLabel("height"), BlackboardParameter<int>.Item(new Variable<int>("copy")));
            BlackboardLabel.Build(("Test", new Arbor.Sequence(viaKey, viaSameKey, viaOtherKey, viaLabel)));

            var uid = viaKey.ValueId.identifier.uid;
            Assert.AreNotEqual(0, uid);
            Assert.AreEqual(uid, viaSameKey.ValueId.identifier.uid);
            Assert.AreEqual(uid, viaOtherKey.ValueId.identifier.uid);
            Assert.AreEqual(uid, viaLabel.SourceId.identifier.uid);

            var state = new Arbor.State(Dec.Database<Arbor.TreeDec>.Get("Test"));
            state.Update();
            DoCloneBehavior(cloneBehavior, ref state);
            state.Update();

            using (new Arbor.State.Scope(state))
            {
                Assert.AreEqual(new[] { "copy", "height" }, state.Blackboard().GetAll_Debug().Select(pair => pair.Key).OrderBy(label => label).ToArray());
                Assert.AreEqual(30, viaLabel.TargetId.Get());
            }
        }

        // A tree whose parameters name variables is the same tree as one naming labels, or one built in code, down to its signatures, so a save of any loads into the others.
        [Test]
        public void Resolve_MatchesLabelAndCodeSignatures()
        {
            var minted = BlackboardParameter<int>.Tree("height");
            var height = new Variable<int>("height");
            BlackboardLabel.Build(
                ("Code", new Arbor.Sequence(Write(minted, 10), Write(minted, 20))),
                ("Label", new Arbor.Sequence(Write(ByLabel("height"), 10), Write(ByLabel("height"), 20))),
                ("Item", new Arbor.Sequence(Write(BlackboardParameter<int>.Item(height), 10), Write(BlackboardParameter<int>.Item(height), 20))));

            var code = Dec.Database<Arbor.TreeDec>.Get("Code");
            foreach (var other in new[] { Dec.Database<Arbor.TreeDec>.Get("Label"), Dec.Database<Arbor.TreeDec>.Get("Item") })
            {
                Assert.AreEqual(code.signature, other.signature);
                Assert.AreEqual(code.signatureStructure, other.signatureStructure);
            }
        }

        [Test]
        public void Resolve_SameLabelTwoTypes_Errs()
        {
            var number = Write(BlackboardParameter<int>.Item(new Variable<int>("thing")), 10);
            var text = new BlackboardLabel.TextNode(BlackboardParameter<string>.Item(new Variable<string>("thing")));

            ExpectErrors(() => BlackboardLabel.Build(("Test", new Arbor.Sequence(number, text))), error => error.Contains("thing") && error.Contains("elsewhere"));
        }

        // A variable's label is a bare label once its tree reads it, so it collides with a code-minted parameter of that label exactly as one does, whichever registers first.
        [Test]
        public void Resolve_LabelCollidesWithCodeParameter_Errs([Values] bool itemFirst)
        {
            var viaItem = Write(BlackboardParameter<int>.Item(new Variable<int>("height")), 10);
            var minted = Write(BlackboardParameter<int>.Tree("height"), 20);
            var sequence = itemFirst ? new Arbor.Sequence(viaItem, minted) : new Arbor.Sequence(minted, viaItem);

            ExpectErrors(() => BlackboardLabel.Build(("Test", sequence)), error => error.Contains("height"));
        }

        // A variable with no label names nothing; its parameter is left a constant.
        [Test]
        public void Resolve_EmptyLabel_Errs([Values(null, "")] string label)
        {
            var node = Write(BlackboardParameter<int>.Item(new Variable<int>(label)), 10);
            Assert.IsFalse(node.ValueId.IsConstant());

            ExpectErrors(() => BlackboardLabel.Build(("Test", node)), error => error.Contains("empty label"));
            Assert.IsNull(node.ValueId.item);
            Assert.IsTrue(node.ValueId.IsConstant());
        }

        [Test]
        public void Item_Null_Errs()
        {
            BlackboardParameter<int> parameter = default;
            ExpectErrors(() => parameter = BlackboardParameter<int>.Item(null), error => error.Contains("null key"));
            Assert.IsTrue(parameter.IsConstant());
        }

        // A parameter naming a variable belongs to no tree until one builds with it.
        [Test]
        public void Get_Unresolved_Errs()
        {
            var parameter = BlackboardParameter<int>.Item(new Variable<int>("height"));
            BlackboardLabel.Build(("Test", new Succeed()));

            var state = new Arbor.State(Dec.Database<Arbor.TreeDec>.Get("Test"));
            using (new Arbor.State.Scope(state))
            {
                ExpectErrors(() => parameter.Get(), error => error.Contains("resolved"));
                ExpectErrors(() => parameter.Set(4), error => error.Contains("resolved"));
            }
        }

        // A save holds no variable: a resolved parameter it records as its tree's registration index, a constant as its constant, neither with an item position.
        [Test]
        public void Save_WorkerLocal_HoldsNoItem([Values] CloneBehavior cloneBehavior, [Values] bool constantSource)
        {
            var source = constantSource ? BlackboardParameter<int>.Constant(5) : BlackboardParameter<int>.Item(new Variable<int>("source"));
            var copy = new CopyNode(source, BlackboardParameter<int>.Item(new Variable<int>("target")));
            var root = new Arbor.Sequence(Write(BlackboardParameter<int>.Item(new Variable<int>("source")), 5), copy);
            BlackboardLabel.Build(("Test", root));

            var state = new Arbor.State(Dec.Database<Arbor.TreeDec>.Get("Test"));
            state.Update();

            var saved = Dec.Recorder.Write(state);
            Assert.That(saved, Does.Not.Contain("<" + BlackboardParameter<int>.ItemLabel));
            Assert.That(saved, Does.Not.Contain("<label>"));

            DoCloneBehavior(cloneBehavior, ref state);
            state.Update();

            using (new Arbor.State.Scope(state))
            {
                Assert.AreEqual(5, copy.TargetId.Get());
            }
        }
    }
}
