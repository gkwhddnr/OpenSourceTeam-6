using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using Random = UnityEngine.Random;

namespace OpenSourceTeam6.UI.EditorTests
{
    public sealed class FloorSpillTests
    {
        private const BindingFlags PrivateInstance = BindingFlags.NonPublic | BindingFlags.Instance;
        private GameObject store;
        private GameObject populationRoot;
        private Component controller;
        private Type controllerType;
        private Random.State randomState;

        [SetUp]
        public void SetUp()
        {
            randomState = Random.state;
            store = new GameObject("Floor spill test store");
            populationRoot = new GameObject("Floor spill test customers");
            controllerType = Type.GetType("OpenSourceTeam6.UI.Unity.StoreCleanlinessEventController, OpenSourceTeam6.UI.Unity", true);
            Type populationType = Type.GetType("OpenSourceTeam6.Customers.Unity.NpcPopulationController, OpenSourceTeam6.Customers.Unity", true);
            controller = store.AddComponent(controllerType);
            Component population = populationRoot.AddComponent(populationType);
            Call("Initialize", null, null, population);
            Call("ResetForDay", 2);
        }

        [TearDown]
        public void TearDown()
        {
            UnityEngine.Object.DestroyImmediate(store);
            UnityEngine.Object.DestroyImmediate(populationRoot);
            Random.state = randomState;
        }

        [Test]
        public void CustomerInsideDuringCooldownOrAtCapacityRemainsEligible()
        {
            Assert.That((float)Field("spillChancePerCustomerEntry").GetValue(controller), Is.EqualTo(0.28f));
            Assert.That(Cooldown, Is.EqualTo(8f));
            Field("spillChancePerCustomerEntry").SetValue(controller, 1f);
            Field("maxActiveSpills").SetValue(controller, 1);
            HashSet<Transform> evaluated = (HashSet<Transform>)Field("evaluatedCustomers").GetValue(controller);
            IList pending = (IList)Field("pendingDrops").GetValue(controller);
            Transform earlyCustomer = AddCustomer(1);

            Call("ScanEnteringCustomersForSpills");
            Assert.That(evaluated, Is.Empty);
            Assert.That(pending, Is.Empty);

            Call("TickSpillSpawnCooldown", 8f);
            Call("ScanEnteringCustomersForSpills");
            Assert.That(evaluated, Does.Contain(earlyCustomer));
            Assert.That(pending.Count, Is.EqualTo(1));
            Assert.That(Cooldown, Is.EqualTo(18f));

            Transform waitingCustomer = AddCustomer(2);
            Call("TickSpillSpawnCooldown", 18f);
            Call("ScanEnteringCustomersForSpills");
            Assert.That(evaluated.Contains(waitingCustomer), Is.False);

            pending.Clear();
            Call("ScanEnteringCustomersForSpills");
            Assert.That(evaluated, Does.Contain(waitingCustomer));
            Assert.That(pending.Count, Is.EqualTo(1));
        }

        [TestCase(1f, 18f)]
        [TestCase(0.6f, 10.8f)]
        public void AuditPressureShortensSpawnCooldown(float pressure, float expectedSeconds)
        {
            Call("SetPressureModifier", pressure, 1f);
            Field("spillSpawnCooldownRemaining").SetValue(controller, 18f);
            Call("TickSpillSpawnCooldown", expectedSeconds - 0.1f);
            Assert.That(Cooldown, Is.GreaterThan(0f));
            Call("TickSpillSpawnCooldown", 0.2f);
            Assert.That(Cooldown, Is.EqualTo(0f));
        }

        private float Cooldown => (float)Field("spillSpawnCooldownRemaining").GetValue(controller);

        private Transform AddCustomer(int id)
        {
            var customer = new GameObject($"손님 {id}");
            customer.transform.SetParent(populationRoot.transform, false);
            return customer.transform;
        }

        private FieldInfo Field(string name) => controllerType.GetField(name, PrivateInstance);

        private void Call(string name, params object[] args) =>
            controllerType.GetMethod(name, BindingFlags.Public | PrivateInstance).Invoke(controller, args);
    }
}
