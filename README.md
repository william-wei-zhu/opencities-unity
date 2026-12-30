# OpenCities for Unity

Put a real city into your Unity scene: buildings, streets, parks, water, bridges, trees and hills at their real size. It is free and open source, with no key and no sign-up.

The cities come from [OpenCities](https://opencities.dev), an open-source 3D map of real cities and national parks.

## Install

You need Unity 2022.3 or newer.

1. Open **Window > Package Manager**.
2. Press **+** and choose **Add package from git URL**.
3. Paste `https://github.com/william-wei-zhu/opencities-unity.git`.

On a Mac with an Apple chip, Unity 2022.3's Package Manager needs Rosetta. If it then stops with an `xcrun` error, Apple's Git can't run as an Intel program: download this repository instead and choose **Add package from disk**.

## Your first city

1. In the menu, choose **GameObject > OpenCities > City**.
2. Pick a city in the inspector. It starts with Lisbon.
3. Press **Preview in the scene** to see it right away, or press Play.

There is also a demo: open the package in the Package Manager, go to **Samples**, and import **Lisbon**. You can fly around it and click a building for its name.

## Settings

| Setting | What it does |
| --- | --- |
| **City** and **Id** | Which place to load, such as `pt/lisbon` |
| **Custom Center** | Choose the middle by latitude and longitude. Otherwise it is the city's best-known spot |
| **Radius** | How many meters to load in each direction. 0 loads the whole map |
| **Load On Start** | Loads the city when the game starts |
| **Trees** | Turn them off for a lighter scene |
| **Colliders** | Lets things stand on the ground and bump into buildings |
| **Show Credit** | Shows the credit that the data's license requires. See below |
| **Home** | Where the city files are, if you serve your own copy |

One unit is a meter. X is east, Y is up and Z is north, and height 0 is `Elevation` meters above the sea.

## From a script

```csharp
using OpenCities;
using UnityEngine;

public class Example : MonoBehaviour
{
    public OpenCity city;

    async void Start()
    {
        city.loadOnStart = false;
        city.place = "pt/lisbon";
        city.radius = 1000;
        await city.Load();

        // A spot on the map, 2 meters above the ground.
        transform.position = city.ToWorld(38.7078, -9.1366, 2);

        // The building there, if there is one.
        CityBuilding building = city.BuildingAt(transform.position);
        if (building != null) Debug.Log($"{building.Name}, {building.Height} m");
    }
}
```

- `OpenCitiesPlaces.List()` gives every city, with its id, name and position.
- `Buildings` lists the buildings that were loaded, and `GroundAt` gives the height of the ground.
- `ToLatLon` turns a spot in your scene back into a latitude and longitude.
- `Clear()` takes the city away and frees its memory.

## The credit

**The city data's license, the ODbL, requires a credit that people can see.** The component shows it in the corner by itself, with every source of that city.

If it doesn't suit your game, turn off **Show Credit** and show the text of `OpenCity.Credit` somewhere that is easy to find, such as a credits screen. Pictures and videos of the city need the credit too.

You may sell a game that uses these cities. If you publish a changed version of the city data itself, share it under the ODbL as well. [How to credit OpenCities](https://github.com/william-wei-zhu/opencities/blob/main/ATTRIBUTION.md) has the details.

## Good to know

- **It needs the internet.** A city is downloaded each time it loads. To work offline, serve or ship the files yourself and set **Home**.
- **Render pipelines:** it is tested in Unity 2022.3 on a Mac, with the Built-in Render Pipeline and the Universal Render Pipeline (URP). HDRP isn't supported.
- **Shadows:** a new Unity project draws them only close to the camera. For a view over a city, raise the shadow distance in your quality settings or URP asset.
- **What is estimated:** some building heights, and the look of most walls, windows and roofs. Building facts come from open map data and may be incomplete.
- **It is simpler than opencities.dev.** The site's aerial photos and its most detailed landmark models aren't included.
- **On the web,** a city is worked out on the only thread there is, so the page stops for a moment while it loads.

## License

The code is under the [MIT License](LICENSE.md). City data is under the ODbL, and some cities use other open sources too. See [Third Party Notices](Third%20Party%20Notices.md).
