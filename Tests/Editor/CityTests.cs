using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace OpenCities.Tests
{
    public class CityTests
    {
        const string Place = @"{""id"":""xx/test"",""name"":""Test"",""center"":[60,10],""reach"":500,""style"":""city"",""sources"":[{""name"":""OpenStreetMap contributors"",""license"":""ODbL-1.0""},{""name"":""A survey"",""license"":""CC BY 4.0""},{""name"":""Old photos"",""license"":""Public domain""}]}";
        const string Scene = @"{""reach"":500,""land"":[],""buildings"":[[""w1"",60,0,0,40,0,40,40,0,40],[0,20,1800,0,1840,0,1840,40,1800,40]],
            ""parts"":[[80,0,2,20,0,3,""#ffffff"","""",7,""w2"",200,200,240,200,240,240,200,240]],""stadiums"":[],""roads"":[[6,-2000,0,2000,0]],""green"":[[-100,-100,-50,-100,-50,-50,-100,-50]],""water"":[],
            ""decks"":[[8,-100,300,20,100,300,20]]}";
        static CityPlan Build(string scene = Scene, double radius = 200, byte[] trees = null, string edits = "{}") =>
            CityBuilder.Build(Json.Parse(Place), Json.Parse(scene), Json.Parse(edits), Json.Parse(@"{""w1"":{""name"":""Tall House"",""use"":""office""}}"), Json.Parse(Resources.Load<TextAsset>("OpenCities/styles").text), trees ?? new byte[0], null, null, radius, true);

        [Test]
        public void JsonReadsWhatACityFileHolds()
        {
            var all = Json.Parse(@" {""a"":[1,-2.5,3e2],""b"":[""w1"",4,[5]],""c"":""\u00e9\n\""x"",""d"":true,""e"":null} ");
            Assert.AreEqual(new[] { 1, -2.5, 300 }, all["a"].Numbers);
            Assert.AreEqual("w1", all["b"][0].Text());
            Assert.AreEqual(4, all["b"].Numbers[1]);
            Assert.AreEqual(5, all["b"][2].Numbers[0]);
            Assert.AreEqual("\u00e9\n\"x", all["c"].Text());
            Assert.IsTrue(all["d"].IsTrue);
            Assert.IsFalse(all["e"].Exists);
            Assert.IsFalse(all["nothing"]["deeper"].Exists);
            Assert.IsEmpty(all["nothing"].Numbers);
            Assert.IsEmpty(all["nothing"].Items);
            Assert.Throws<FormatException>(() => Json.Parse("{\"a\":[1,2"));
            Assert.Throws<FormatException>(() => Json.Parse("[1] 2"));
        }

        [Test]
        public void TrianglesCoverTheirOutline()
        {
            var star = new List<Flat>();
            for (int i = 0; i < 24; i++) { double r = i % 2 == 0 ? 10 : 4, a = i * Math.PI / 12; star.Add(new Flat(Math.Cos(a) * r, Math.Sin(a) * r)); }
            foreach (var ring in new[] { star, Enumerable.Reverse(star).ToList() })
            {
                var order = Shapes.Triangulate(ring);
                double sum = 0;
                for (int i = 0; i < order.Count; i += 3) sum += Shapes.Area(new[] { ring[order[i]], ring[order[i + 1]], ring[order[i + 2]] });
                Assert.AreEqual(Math.Abs(Shapes.Area(ring)), sum, 1e-6);
            }
        }

        [Test]
        public void ClippingKeepsOnlyTheSquare()
        {
            var ring = new List<Flat> { new Flat(-50, -50), new Flat(50, -50), new Flat(50, 50), new Flat(-50, 50) };
            Assert.AreEqual(400, Shapes.Area(Shapes.Clip(ring, 10)), 1e-9);
            Assert.IsNull(Shapes.Clip(ring.Select(p => p + new Flat(200, 0)).ToList(), 10));
        }

        [Test]
        public void ABuildingHasItsHeightNameAndSpot()
        {
            var plan = Build();
            var house = plan.buildings.Single(b => b.Id == "w1");
            Assert.AreEqual("Tall House", house.Name);
            Assert.AreEqual("office", house.Use);
            Assert.AreEqual(30, house.Height);
            Assert.AreEqual(new Vector3(10, 0, 10), house.Position);
            Assert.AreEqual(40, plan.buildings.Single(b => b.Id == "w2").Height);
            // The third one stands 900 meters away.
            Assert.AreEqual(2, plan.buildings.Count);
            Assert.AreEqual(3, Build(radius: 0, scene: Scene.Replace("1800", "900").Replace("1840", "940")).buildings.Count);
        }

        [Test]
        public void EveryTriangleFacesTheWayItsLightSays()
        {
            foreach (var layer in Build(trees: new byte[] { 100, 0, 100, 0, 100, 0, 120, 0, 100, 0, 52, 8, 140, 0, 100, 0, 28, 12 }).layers)
            {
                var mesh = layer.mesh.Make(layer.name);
                var spots = mesh.vertices;
                var normals = mesh.normals;
                var order = mesh.triangles;
                Assert.Greater(order.Length, 0, layer.name);
                for (int i = 0; i < order.Length; i += 3)
                {
                    Vector3 a = spots[order[i]], facing = Vector3.Cross(spots[order[i + 1]] - a, spots[order[i + 2]] - a);
                    Vector3 light = normals[order[i]] + normals[order[i + 1]] + normals[order[i + 2]];
                    if (facing.magnitude > 1e-4f) Assert.Greater(Vector3.Dot(facing, light), -1e-4f, $"{layer.name}, triangle {i / 3}");
                }
                UnityEngine.Object.DestroyImmediate(mesh);
            }
        }

        [Test]
        public void NothingReachesPastTheSquareExceptWhatStandsOnItsEdge()
        {
            foreach (var layer in Build().layers.Where(l => l.name != "Roads"))
            {
                var mesh = layer.mesh.Make(layer.name);
                Assert.LessOrEqual(mesh.bounds.max.x, 201, layer.name);
                Assert.GreaterOrEqual(mesh.bounds.min.x, -201, layer.name);
                UnityEngine.Object.DestroyImmediate(mesh);
            }
        }

        [Test]
        public void HillsCountFromTheNorthwest()
        {
            // Three by three heights in decimeters: 100 in the northwest, 0 elsewhere.
            string hills = Scene.Replace(@"""land"":[]", @"""land"":[],""hills"":{""half"":500,""across"":3,""low"":12,""steps"":[1000,-1000,0,0,0,0,0,0,0]}");
            var plan = Build(hills, 0);
            Assert.AreEqual(12, plan.elevation);
            Assert.AreEqual(100, plan.ground.At(-500, 500), 0.5);
            Assert.AreEqual(0, plan.ground.At(500, 500), 0.01);
            Assert.AreEqual(0, plan.ground.At(-500, -500), 0.01);
        }

        [Test]
        public void ARoofOnABentBuildingStaysOverItsWalls()
        {
            // An L with wings 10 meters wide. The open corner between them has to stay open.
            string bent = Scene.Replace(@"""parts"":[[80", @"""parts"":[[40,0,1,10,0,0,"""","""",9,""w9"",-200,-200,-100,-200,-100,-180,-180,-180,-180,-100,-200,-100],[80");
            foreach (var layer in Build(bent).layers.Where(l => l.name.StartsWith("Buildings")))
            {
                var mesh = layer.mesh.Make(layer.name);
                var spots = mesh.vertices;
                var order = mesh.triangles;
                for (int i = 0; i < order.Length; i += 3)
                {
                    Vector3 middle = (spots[order[i]] + spots[order[i + 1]] + spots[order[i + 2]]) / 3;
                    Assert.IsFalse(middle.x > -89.5f && middle.x < -50 && middle.z > -89.5f && middle.z < -50, $"A piece of roof hangs over the corner at {middle}");
                }
                UnityEngine.Object.DestroyImmediate(mesh);
            }
        }

        [Test]
        public void ContributedShapesReplaceTheMapsOwn()
        {
            string edits = @"{""buildings"":{""w1"":{""id"":""w1"",""name"":""New Name"",""sections"":[{""outline"":[[60,10],[60,10.0004],[60.0002,10.0004],[60.0002,10]],""top"":44,""roof"":""gable"",""roofHeight"":4}]}}}";
            var house = Build(edits: edits).buildings.Single(b => b.Id == "w1");
            Assert.AreEqual(44, house.Height);
            Assert.AreEqual("New Name", house.Name);
        }

        [Test]
        public void TheCreditNamesEverySourceThatAsksForIt()
        {
            string credit = Build().credit;
            StringAssert.Contains("OpenCities (opencities.dev)", credit);
            StringAssert.Contains("© OpenStreetMap contributors", credit);
            StringAssert.Contains("© A survey", credit);
            StringAssert.Contains("ODbL", credit);
            StringAssert.DoesNotContain("Old photos", credit);
        }

        [Test]
        public void ASpotOutsideTheMapIsRefused() => Assert.Throws<ArgumentException>(() => CityBuilder.Build(Json.Parse(Place), Json.Parse(Scene), Json.Parse("{}"), Json.Parse("{}"), Json.Parse(Resources.Load<TextAsset>("OpenCities/styles").text), new byte[0], 61, 10, 200, true));
    }
}
