namespace EarthUnscripted.Radio
{
    // Set only when the decoded segment starts. A queued song, station link,
    // or refreshed catalogue must never replace the actual playing title.
    public sealed class RadioTrackDisplay
    {
        public string SongLabel {get;private set;}="";
        public void Begin(RadioSegment segment)
        {
            Clear();
            if(segment?.type!="song"||segment.record==null)return;
            string artist=((string)segment.record["artist"]??"").Trim();
            string title=((string)segment.record["title"]??"").Trim();
            SongLabel=artist.Length==0?title:title.Length==0?artist:artist+" — "+title;
        }
        public string Summary(string station)=>SongLabel.Length==0?station:station+" · "+SongLabel;
        public void Clear(){SongLabel="";}
    }
}
