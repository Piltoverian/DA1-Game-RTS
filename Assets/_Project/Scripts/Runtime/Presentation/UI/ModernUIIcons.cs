using System;
using ModernWarfare;
using UnityEngine;

// Local Modern Warfare artwork; the original scenario's art remains independent.
public sealed class ModernUIIcons : ScriptableObject
{
    [Serializable] public struct Entry { public string Id; public Sprite Sprite; }
    public Entry[] Entries;
    public GameDataRegistry Registry;
    static ModernUIIcons cached;
    public static GameDataRegistry CatalogRegistry
    {
        get { if (!cached) cached = Resources.Load<ModernUIIcons>("ModernUIIcons"); return cached ? cached.Registry : null; }
    }
    public static Sprite Get(string id)
    {
        if (!cached) cached = Resources.Load<ModernUIIcons>("ModernUIIcons");
        if (cached && cached.Entries != null)
            foreach (var entry in cached.Entries) if (entry.Id == id) return entry.Sprite;
        return null;
    }
    public static string Role(Person person) => person.Profession == Profession.Combat && person.AntiTank ? "AntiTankPerson" : person.Profession.ToString();
    public static void Draw(Rect rect, Sprite sprite)
    {
        if (!sprite) return;
        var uv = sprite.textureRect; var texture = sprite.texture;
        GUI.DrawTextureWithTexCoords(rect, texture, new Rect(uv.x / texture.width, uv.y / texture.height, uv.width / texture.width, uv.height / texture.height));
    }
}
