// Material Inspector — one inspector row's description (the material-side twin of VfxExposedParam).
//
// Built once per Rebuild from the Shader Graph metadata (category + order) and the shader's property
// table (type, flags, attributes, range). Holds no value: values are read/written per material by
// MaterialPropertyModel, so the same MatParam serves every edited target (multi-edit).

using System.Collections.Generic;
using UnityEngine.Rendering;

namespace MaterialInspector.EditorTools
{
    // How a row is edited. Decided once by MaterialPropertyLayout.Classify from the shader property type,
    // its attributes ([Toggle], [Enum], [IntRange] …) and the Shader Graph property type (vector size).
    internal enum MatParamKind
    {
        Float,       // FloatField
        Range,       // Slider (Range type, [PowerSlider])
        IntRange,    // SliderInt ([IntRange])
        Int,         // IntegerField (Int / Integer type)
        Toggle,      // Toggle ([Toggle], [ToggleUI], [ToggleOff], [MaterialToggle]; SG booleans + bool keywords)
        Enum,        // PopupField ([Enum], [KeywordEnum]; SG enum keywords)
        Color,       // ColorField (HDR from the property flags)
        Vector,      // Vector2/3/4Field (size from the Shader Graph type)
        Texture,     // ObjectField (type from the texture dimension)
        ScaleOffset, // the "Tiling / Offset" sub-row of a texture without [NoScaleOffset] (Vector4: scale xy, offset zw)
        Compound,    // a Shader Graph compound input (virtual texture): a card holding its sub-properties
    }

    internal sealed class MatParam
    {
        public string Name;       // shader property reference (_Foo); for ScaleOffset the texture's name
        public string Label;      // display name
        public string Tooltip;
        public string Category;   // display category ("General" for Shader Graph's unnamed one)
        public string SubCategory; // "mask" for a blackboard category named "Toto/mask"; null = the category's own
        public MatParamKind Kind;
        public int Depth;         // 0 = top level, 1 = child of a Compound card
        public int ShaderIndex = -1;

        public int Dims = 4;      // Vector: 2..4
        public bool Hdr;          // Color
        public float Min, Max;    // Range / IntRange
        public List<string> EnumNames;
        public List<float> EnumValues;
        public TextureDimension TexDim = TextureDimension.Tex2D;
        public bool IsKeyword;    // a Shader Graph keyword (bool / enum) exposed as a material property

        public bool IsStruct => Kind == MatParamKind.Compound;

        // Identity used for favorites, refreshers and collapse keys. A texture and its Tiling/Offset
        // sub-row share Name, so the sub-row gets its own key.
        public string Key => Kind == MatParamKind.ScaleOffset ? Name + "_ST" : Name;

        public override string ToString() => $"{Name} [{Kind}] cat='{Category}{(SubCategory != null ? "/" + SubCategory : "")}'";
    }
}
