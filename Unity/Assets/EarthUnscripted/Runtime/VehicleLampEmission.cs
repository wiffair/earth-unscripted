using UnityEngine;
namespace EarthUnscripted
{
    public static class VehicleLampEmission
    {
        public static void Set(Material material,Color colour)
        {
            if(!material)return;
            // Lamp colours are display-relative artistic values shared with the
            // standard renderer, not HDRP radiometric nits. Inverse pre-exposure
            // keeps the emitting lens visible in daylight without raising beams,
            // changing scene exposure or making the painted body itself emissive.
            if(material.HasProperty("_EmissiveExposureWeight"))material.SetFloat("_EmissiveExposureWeight",0);
            if(material.HasProperty("_EmissiveColor"))material.SetColor("_EmissiveColor",colour);
            else material.EnableKeyword("_EMISSION");
            if(material.HasProperty("_EmissionColor"))material.SetColor("_EmissionColor",colour);
        }
    }
}
