using System;using System.Collections.Generic;using UnityEngine;
namespace EarthUnscripted
{
 public static class TrafficSignVectorLegend
 {
  // Compact uppercase geometric lettering. Shared sign meshes, no live font atlas.
  static readonly Dictionary<char,string> paths=new Dictionary<char,string>{
   {'A',"0,0 .32,1 .64,0|.13,.4 .51,.4"},{'B',"0,0 0,1 .4,1 .62,.84 .4,.53 0,.53|.4,.53 .65,.36 .65,.16 .4,0 0,0"},
   {'C',".62,.85 .45,1 .17,1 0,.8 0,.2 .17,0 .45,0 .62,.15"},{'D',"0,0 0,1 .38,1 .65,.75 .65,.25 .38,0 0,0"},
   {'E',".64,1 0,1 0,0 .64,0|0,.52 .5,.52"},{'F',"0,0 0,1 .64,1|0,.52 .5,.52"},
   {'G',".64,.85 .46,1 .18,1 0,.8 0,.2 .18,0 .48,0 .64,.18 .64,.5 .37,.5"},{'H',"0,0 0,1|.64,0 .64,1|0,.5 .64,.5"},
   {'I',".08,1 .56,1|.32,1 .32,0|.08,0 .56,0"},{'J',".08,1 .64,1 .64,.2 .45,0 .18,0 0,.2"},
   {'K',"0,0 0,1|.64,1 0,.46 .64,0"},{'L',"0,1 0,0 .64,0"},{'M',"0,0 0,1 .32,.48 .64,1 .64,0"},
   {'N',"0,0 0,1 .64,0 .64,1"},{'O',".16,0 0,.2 0,.8 .16,1 .48,1 .64,.8 .64,.2 .48,0 .16,0"},
   {'P',"0,0 0,1 .45,1 .64,.8 .64,.65 .45,.5 0,.5"},{'Q',".16,0 0,.2 0,.8 .16,1 .48,1 .64,.8 .64,.2 .48,0 .16,0|.36,.25 .7,-.06"},
   {'R',"0,0 0,1 .45,1 .64,.8 .64,.65 .45,.5 0,.5|.34,.5 .68,0"},{'S',".64,.85 .47,1 .17,1 0,.82 0,.65 .17,.52 .47,.48 .64,.34 .64,.17 .47,0 .17,0 0,.15"},
   {'T',"0,1 .64,1|.32,1 .32,0"},{'U',"0,1 0,.2 .18,0 .46,0 .64,.2 .64,1"},{'V',"0,1 .32,0 .64,1"},
   {'W',"0,1 .12,0 .32,.5 .52,0 .64,1"},{'X',"0,0 .64,1|0,1 .64,0"},{'Y',"0,1 .32,.5 .64,1|.32,.5 .32,0"},
   {'Z',"0,1 .64,1 0,0 .64,0"},{'?',"0,.8 .15,1 .5,1 .64,.8 .64,.65 .32,.45 .32,.3|.32,.04 .32,.07"}};
  public static bool Supports(string words){foreach(char c in words)if(c!=' '&&c!='\n'&&!paths.ContainsKey(c))return false;return !string.IsNullOrWhiteSpace(words);}
  public static void Build(Mesh mesh,string words,Vector2 size)
  {
   var vertices=new List<Vector3>();var indices=new List<int>();float y=0;
   foreach(string line in words.Split('\n'))
   {
    float x=-(line.Length*.82f-.18f)*.5f;
    foreach(char letter in line)
    {
     if(paths.TryGetValue(letter,out string glyph))foreach(string stroke in glyph.Split('|'))
     {
      Vector2 previous=default;bool first=true;
      foreach(string point in stroke.Split(' '))
      {
       var xy=point.Split(',');var next=new Vector2(float.Parse(xy[0],System.Globalization.CultureInfo.InvariantCulture)+x,float.Parse(xy[1],System.Globalization.CultureInfo.InvariantCulture)+y);
       if(!first){var d=(next-previous).normalized;var side=new Vector2(-d.y,d.x)*.043f;int at=vertices.Count;vertices.Add(previous-side);vertices.Add(previous+side);vertices.Add(next+side);vertices.Add(next-side);indices.AddRange(new[]{at,at+1,at+2,at,at+2,at+3});}previous=next;first=false;
      }
     }
     x+=.82f;
    }
    y-=1.25f;
   }
   if(vertices.Count==0)throw new ArgumentException("Empty vector sign legend");var bounds=new Bounds(vertices[0],Vector3.zero);foreach(var v in vertices)bounds.Encapsulate(v);float scale=Math.Min(size.x/Math.Max(.001f,bounds.size.x),size.y/Math.Max(.001f,bounds.size.y));for(int i=0;i<vertices.Count;i++)vertices[i]=(vertices[i]-bounds.center)*scale;
   mesh.Clear();mesh.SetVertices(vertices);mesh.SetTriangles(indices,0);mesh.RecalculateNormals();mesh.RecalculateBounds();
  }
 }
}
