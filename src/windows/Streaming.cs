namespace VoiceDesktop
{
    internal sealed partial class Desk
    {
        private string quickRequest="";
        private bool choosingStream,switchRequest;
        private bool StreamSelection=>pref.continuous!=0 || choosingStream || quickRequest.Length!=0;

        private void SelectDictationMode(int index)
        {
            if(busy||preparing||SessionActive||pending.Length!=0||transfer.Length!=0)
            {
                Notify("Finish the current task first.");
                return;
            }
            if(index!=0&&!Catalog.Streams(data.speech.selected))
            {
                // A Standard model stays selected until a streaming file is ready.
                choosingStream=true;
                Go("models");
                return;
            }
            if(index!=pref.continuous)Set("continuous",index);
        }
    }
}
