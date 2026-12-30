using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace OpenCities.Editor
{
    [CustomEditor(typeof(OpenCity))]
    sealed class OpenCityEditor : UnityEditor.Editor
    {
        static List<PlaceSummary> places;
        static bool asked;
        static string trouble;

        [MenuItem("GameObject/OpenCities/City", false, 10)]
        static void Create(MenuCommand command)
        {
            var own = new GameObject("Open City");
            GameObjectUtility.SetParentAndAlign(own, command.context as GameObject);
            own.AddComponent<OpenCity>();
            Undo.RegisterCreatedObjectUndo(own, "Create Open City");
            Selection.activeObject = own;
        }

        async void Ask()
        {
            asked = true;
            trouble = null;
            try { places = await OpenCitiesPlaces.List(); }
            catch (Exception e) { trouble = e.Message; }
            if (this) Repaint();
        }

        public override void OnInspectorGUI()
        {
            var city = (OpenCity)target;
            if (!asked) Ask();
            serializedObject.Update();
            var place = serializedObject.FindProperty("place");
            var chosen = places?.FirstOrDefault(p => p.Id == place.stringValue);
            var spot = EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), new GUIContent("City"));
            using (new EditorGUI.DisabledScope(places == null))
                if (EditorGUI.DropdownButton(spot, new GUIContent(chosen != null ? chosen.Label : places == null ? "Getting the list..." : place.stringValue), FocusType.Keyboard)) Choose(spot);
            if (trouble != null)
            {
                EditorGUILayout.HelpBox($"The list of cities could not be loaded. You can still type an id. {trouble}", MessageType.Warning);
                if (GUILayout.Button("Try again")) Ask();
            }
            EditorGUILayout.PropertyField(place, new GUIContent("Id", place.tooltip));
            var custom = serializedObject.FindProperty("customCenter");
            EditorGUILayout.PropertyField(custom);
            if (custom.boolValue)
            {
                EditorGUI.indentLevel++;
                EditorGUILayout.PropertyField(serializedObject.FindProperty("latitude"));
                EditorGUILayout.PropertyField(serializedObject.FindProperty("longitude"));
                EditorGUI.indentLevel--;
            }
            foreach (string name in new[] { "radius", "loadOnStart", "trees", "colliders", "showCredit", "home", "onLoaded" }) EditorGUILayout.PropertyField(serializedObject.FindProperty(name));
            serializedObject.ApplyModifiedProperties();

            if (!city.showCredit) EditorGUILayout.HelpBox("The city data's license requires a credit that people can see. Show the text of OpenCity.Credit in your game, such as on a credits screen that is easy to find.", MessageType.Warning);
            EditorGUILayout.Space();
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(city.IsLoading || !city.isActiveAndEnabled)) if (GUILayout.Button(city.IsLoading ? "Loading..." : Application.isPlaying ? "Load now" : "Preview in the scene")) Load(city);
                using (new EditorGUI.DisabledScope(!city.IsLoaded && !city.IsLoading)) if (GUILayout.Button("Clear")) city.Clear();
            }
            if (city.Error != null) EditorGUILayout.HelpBox(city.Error, MessageType.Error);
            if (city.IsLoaded) EditorGUILayout.HelpBox($"{city.CityName}: {city.Buildings.Count:N0} buildings.\n\n{city.Credit}", MessageType.Info);
            if (city.IsLoading) Repaint();
        }

        async void Load(OpenCity city)
        {
            try { await city.Load(); }
            catch (Exception e) { Debug.LogWarning($"OpenCities: {e.Message}", city); }
            if (this) Repaint();
            SceneView.RepaintAll();
        }

        void Choose(Rect spot)
        {
            var menu = new GenericMenu();
            string now = serializedObject.FindProperty("place").stringValue;
            foreach (var p in places)
            {
                string id = p.Id;
                // A slash would open another menu.
                string label = p.Label.Replace("/", "\u2215"), first = label.Substring(0, 1).ToUpperInvariant();
                menu.AddItem(new GUIContent($"{first}/{label}"), id == now, () =>
                {
                    serializedObject.Update();
                    serializedObject.FindProperty("place").stringValue = id;
                    // The spot belonged to the city before.
                    serializedObject.FindProperty("customCenter").boolValue = false;
                    serializedObject.ApplyModifiedProperties();
                });
            }
            menu.DropDown(spot);
        }
    }
}
