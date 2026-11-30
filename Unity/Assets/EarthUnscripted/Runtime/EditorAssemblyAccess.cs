// Editor verification uses the internal runtime contracts without making them public.
#if UNITY_EDITOR
using System.Runtime.CompilerServices;
[assembly: InternalsVisibleTo("Assembly-CSharp-Editor")]
#endif
