#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using Codetective.Gameplay;
using Codetective.Interaction;
using Codetective.Operations;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Codetective.Terminal.Tests.UI
{
    public sealed class ClinicPropModelTests
    {
        // The scene scripts are in Assembly-CSharp. Exercise the same loader as the desk.
        private static Type SceneType(string name) => AppDomain.CurrentDomain.GetAssemblies()
            .Select(a => a.GetType("Codetective.Gameplay." + name)).First(t => t != null);

        private static IEnumerable<string> Models()
        {
            yield return "Coffee";
            yield return "Floppy35";
            yield return "Floppy525";
            yield return "NewspaperOpen";
            yield return "NewspaperRoll";
            foreach (string shape in Enum.GetNames(typeof(ClinicPropShape))) yield return shape;
            foreach (string shape in Enum.GetNames(typeof(ClinicItemShape)))
                if (shape != nameof(ClinicItemShape.Unassigned)) yield return shape;
        }

        private static GameObject Attach(string name)
        {
            var item = new GameObject("Test prop");
            try
            {
                var attached = SceneType("ClinicPropModels").GetMethod("TryAttach").Invoke(null, new object[] { item.transform, name });
                Assert.That(attached, Is.True, name);
                return item;
            }
            catch
            {
                Object.DestroyImmediate(item);
                throw;
            }
        }

        [TestCaseSource(nameof(Models))]
        public void ImportedModelsHavePhysicalAxesUvsAndSharedLitMaterials(string name)
        {
            GameObject item = Attach(name);
            try
            {
                var model = item.transform.Find(name);
                Assert.That(Vector3.Distance(model.Find("PivotUp").position, Vector3.up * .1f), Is.LessThan(.0001f));
                Assert.That(Vector3.Distance(model.Find("PivotBack").position, Vector3.forward * .1f), Is.LessThan(.0001f));
                Assert.That(item.GetComponentsInChildren<Collider>(), Is.Empty);
                var renderers = item.GetComponentsInChildren<MeshRenderer>();
                Assert.That(renderers, Is.Not.Empty);
                foreach (var part in renderers)
                {
                    var mesh = part.GetComponent<MeshFilter>().sharedMesh;
                    Assert.That(mesh.HasVertexAttribute(VertexAttribute.TexCoord0), Is.True, part.name);
                    Assert.That(mesh.HasVertexAttribute(VertexAttribute.Normal), Is.True, part.name);
                    Material material = part.sharedMaterial;
                    Assert.That(material.shader.name, Is.EqualTo("Universal Render Pipeline/Lit"));
                    Assert.That(material.GetTexture("_BaseMap"), Is.Not.Null, part.name);
                    if (material.IsKeywordEnabled("_NORMALMAP"))
                        Assert.That(material.GetTexture("_BumpMap"), Is.Not.Null, part.name);
                }
                Bounds bounds = renderers[0].bounds;
                foreach (var part in renderers) bounds.Encapsulate(part.bounds);
                Assert.That(bounds.size.x, Is.InRange(.04f, .525f));
                Assert.That(bounds.size.y, Is.InRange(.001f, .08f));
                if (name == "NewspaperRoll")
                    Assert.That(Vector3.Distance(bounds.size, HoldableItem.NewspaperRollSize), Is.LessThan(.0005f));
                if (name == "NewspaperOpen")
                    Assert.That(bounds.max.y, Is.LessThan(.0025f), "Do not occlude the printed article buttons");
            }
            finally { Object.DestroyImmediate(item); }
        }

        [TestCase(false, "Floppy525")]
        [TestCase(true, "Floppy35")]
        public void DiskLabelRemainsEditableAndClearOfTheShell(bool program, string asset)
        {
            var root = new GameObject("Test disk");
            var desk = new GameObject("Desk");
            try
            {
                var carry = desk.AddComponent<ItemCarryController>();
                carry.Initialize(desk.transform);
                var disk = new FloppyDisk { id = "test", program = program, number = 2, title = "Old label" };
                var type = SceneType("DeskFloppy");
                var item = root.AddComponent(type);
                type.GetMethod("Initialize").Invoke(item, new object[] { disk, carry, null });
                Assert.That(root.transform.Find(asset), Is.Not.Null);
                var label = root.GetComponentInChildren<Text>();
                disk.title = "New title";
                type.GetMethod("SetLabel").Invoke(item, new object[] { disk });
                Assert.That(label.text, Does.Contain(disk.Code).And.Contain(disk.title).And.Not.Contain("Old label"));
                var bounds = root.GetComponent<BoxCollider>().bounds;
                Assert.That(label.transform.position.y, Is.GreaterThan(bounds.max.y));
                foreach (var part in root.GetComponentsInChildren<MeshRenderer>())
                {
                    Assert.That(part.bounds.min.x, Is.GreaterThanOrEqualTo(bounds.min.x - .0001f));
                    Assert.That(part.bounds.max.z, Is.LessThanOrEqualTo(bounds.max.z + .0001f));
                }
            }
            finally { Object.DestroyImmediate(root); Object.DestroyImmediate(desk); }
        }

        [Test]
        public void VisitorLiftsOnlyTheCupAndCoffee()
        {
            var item = Attach("Coffee");
            var visitor = new GameObject("Guest");
            try
            {
                Assert.That(item.GetComponentsInChildren<MeshRenderer>().Any(r => r.name.StartsWith("Saucer_")), Is.True);
                Activator.CreateInstance(SceneType("VisitorDrink"), visitor, item.transform);
                var mug = visitor.transform.Find("VisitorMug");
                Assert.That(mug.Find("Tea_Coffee"), Is.Not.Null);
                Assert.That(mug.Find("Mug_Porcelain"), Is.Not.Null);
                Assert.That(mug.GetComponentsInChildren<MeshRenderer>().Any(r => r.name.StartsWith("Saucer_")), Is.False);
                Assert.That(mug.GetComponentsInChildren<Collider>(), Is.Empty);
            }
            finally { Object.DestroyImmediate(item); Object.DestroyImmediate(visitor); }
        }
    }
}
#endif
