using UnityEngine;
namespace EarthUnscripted
{
    // Runtime props are not stored in the finished triangle cache. Applied before
    // the inactive chunk is published, including when its meshes came from cache.
    public static class TransportControlCollisions
    {
        public static bool IsZebraPost(string primitiveName)=>primitiveName=="Belisha post";
        public static void Add(Transform structure,string kind)
        {
            if(kind!="traffic_signals")return;
            var post=structure.gameObject.AddComponent<BoxCollider>();
            post.center=new Vector3(0,1.2f,-.08f);post.size=new Vector3(.065f,2.4f,.065f);
            var head=structure.gameObject.AddComponent<BoxCollider>();
            head.center=new Vector3(0,2.4f,0);head.size=new Vector3(.34f,1.05f,.22f);
        }
    }
}
