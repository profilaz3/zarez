using System;
using System.Collections.Generic;
using Microsoft.Win32;

namespace VoiceDesktop
{
    internal static class Theme
    {
        // Persistent Appearance values are shared with the tray. 0 follows Windows.
        internal const int SystemDefault=0, Light=1, Dark=2, Frost=3, Contrast=4, Graphite=5;
        internal static readonly string[] Names={"Windows","Light","Dark","Frost","Contrast","Graphite"};
        internal static int Id {get;private set;}=Resolve(SystemDefault);
        internal static bool Night=>Id==Dark||Id==Graphite;
        internal static bool Crisp=>Id==Contrast;
        internal static double Radius(double value)
        {
            if(Crisp)return value>=12?8:Math.Min(5,value);
            if(Id==Graphite)return Math.Min(14,value*.85);
            if(Id==Frost)return Math.Min(17,value);
            return value;
        }
        internal static int Resolve(int preference)
            =>preference>=Light&&preference<=Graphite?preference:WindowsDark()?Dark:Light;
        private static bool WindowsDark()
        {
            try
            {
                const string key=@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
                return (Registry.GetValue(key,"AppsUseLightTheme",1) as int?)==0;
            }
            catch(System.Security.SecurityException){return false;}
            catch(UnauthorizedAccessException){return false;}
            catch(System.IO.IOException){return false;}
        }
        internal static bool Apply(int preference)
        {
            int before=Id;
            Id=Resolve(preference);
            return before!=Id;
        }

        // Existing surfaces address their Light swatch. Named roles are for
        // controls whose colours can vary independently, e.g. the dark rail
        // on Contrast. Resolve once only, even when a colour is another key.
        private static string[] Row(string light,string dark,string frost,string contrast,string graphite)
            =>new[]{light,dark,frost,contrast,graphite};
        private static readonly Dictionary<string,string[]> palette=new Dictionary<string,string[]>{
            //                Light      Dark       Frost      Contrast   Graphite
            {"#FBFAF8",   Row("#FBFAF8","#171716","#EAF2FC","#FFFFFF","#101215")}, // canvas
            {"#FFFFFF",   Row("#FFFFFF","#222220","#FBFCFF","#FFFFFF","#1B1E21")}, // card
            {"#F5F4F0",   Row("#F5F4F0","#1F1F1D","#E6EEF9","#18191B","#1D2024")}, // rail
            {"#E6E4DE",   Row("#E6E4DE","#393835","#CDDBED","#D2D5D8","#383E44")},
            {"#1C1C1B",   Row("#1C1C1B","#FAF8F4","#0B1931","#17181A","#F5F6F8")},
            {"#676661",   Row("#676661","#B7B5AF","#435575","#515457","#B7BEC5")},
            {"#474846",   Row("#474846","#D0D2CC","#344764","#343538","#D0D6DE")},
            {"#777571",   Row("#777571","#A4A29E","#536784","#65676B","#A0AAB4")},
            {"#F1F0EC",   Row("#F1F0EC","#30302F","#E2EBF7","#EFF1F3","#272C31")},
            {"#ECEBE7",   Row("#ECEBE7","#3B3C39","#DCE6F4","#E5E7E9","#363D44")},
            {"#F8F8F6",   Row("#F8F8F6","#272725","#EFF5FC","#F3F4F6","#212529")},
            {"#E3E2DD",   Row("#E3E2DD","#3D3C3A","#C9DAF0","#CACDD1","#424950")},
            {"#C5C3BD",   Row("#C5C3BD","#514F4A","#A4BAD5","#96999D","#57636C")},
            {"#BD3814",   Row("#BD3814","#FF9372","#1157BC","#B8320F","#ABEFD1")},
            {"#922707",   Row("#922707","#FFA386","#0C478F","#902506","#B5FCDC")},
            {"#FDEBE3",   Row("#FDEBE3","#44291F","#E0ECFF","#FFEDE6","#1D3A31")},
            {"#F54B22",   Row("#F54B22","#F54B22","#246DDD","#FA4A1B","#9CE6C8")},
            {"#68559D",   Row("#68559D","#BFB0F6","#574EA2","#554683","#CEBFFC")},
            {"#F0ECFC",   Row("#F0ECFC","#312D43","#EDEAFE","#F0EEFB","#342F48")},
            {"#BB2829",   Row("#BB2829","#FF918A","#B02D3A","#B31D25","#FF9B93")},
            {"#8C5615",   Row("#8C5615","#FFC895","#845116","#78470F","#F8C989")},
            {"#147452",   Row("#147452","#81D8B2","#106846","#106844","#9FE5C6")},
            {"#E5F4ED",   Row("#E5F4ED","#1C392E","#DDF3EC","#E3F4EB","#1B3A30")},
            {"#249362",   Row("#249362","#69CC9D","#109655","#089654","#A0EBCC")},

            // Navigation, selection and actions
            {"@railInk",   Row("#1C1C1B","#FAF8F4","#0C1B34","#FFFFFF","#FFFFFF")},
            {"@railText",  Row("#676661","#B7B5AF","#283954","#F2F2F3","#E1E3E8")},
            {"@railIcon",  Row("#676661","#B7B5AF","#2367C7","#E5E5E7","#CDD3D8")},
            {"@railActive",Row("#BD3814","#FF9372","#145ECB","#FFFFFF","#99E8C8")},
            {"@railRule",  Row("#E6E4DE","#393835","#CBD9EC","#434447","#41474E")},
            {"@railItem",  Row("#FFFFFF","#222220","#FFFFFF","#303133","#3D444B")},
            {"#EBE9E4",   Row("#EBE9E4","#373632","#D6E4F5","#28292B","#30363C")},
            {"#EEEDE9",   Row("#EEEDE9","#121211","#DCE7F5","#EDEFF1","#22262B")},
            {"@segment",   Row("#FFFFFF","#222220","#FFFFFF","#191A1C","#EDF0EF")},
            {"@segmentInk",Row("#1C1C1B","#FAF8F4","#0C1B34","#FFFFFF","#101317")},
            {"#222220",   Row("#222220","#CF3D16","#092F64","#191A1C","#EDF0EF")},
            {"@onAction",  Row("#FFFEFB","#FFFEFB","#FFFFFF","#FFFFFF","#101317")},
            {"#393834",   Row("#393834","#BA3211","#104989","#37393C","#D1DCDD")},
            {"#DA4017",   Row("#DA4017","#DA4017","#1B61C9","#D13D15","#8FDCBC")},
            {"@knob",      Row("#FFFEFB","#FFFEFB","#FFFFFF","#FFFFFF","#152322")},
            {"#90908D",   Row("#90908D","#6C6B67","#8294AB","#7B8085","#75818B")},
            {"#F99C72",   Row("#F99C72","#CF5623","#589EF6","#F69675","#4BB48A")},
            {"#F6F5F2",   Row("#F6F5F2","#2F2E2D","#EDF3FB","#F2F3F4","#282E34")},
            {"#F7F6F3",   Row("#F7F6F3","#2C2B29","#EEF5FD","#F2F3F4","#262A2E")},
            {"#F9F7F3",   Row("#F9F7F3","#2C2B29","#F2F7FE","#F4F5F6","#24282D")},
            {"#282725",   Row("#282725","#42413F","#112E53","#191A1C","#3B474F")},
            {"#59211D19", Row("#59211D19","#8A0B0B0A","#52122F55","#5E111315","#90101416")},

            // List highlights, model labels, and status messages
            {"#FFF2EB",   Row("#FFF2EB","#39261E","#E5F0FF","#FFF3ED","#1F352E")},
            {"#FFF8F3",   Row("#FFF8F3","#30221D","#F0F6FF","#FFF8F3","#1D302A")},
            {"#FFF7F2",   Row("#FFF7F2","#342924","#EBF4FF","#F4F5F6","#24342F")},
            {"#FFF3EC",   Row("#FFF3EC","#412820","#E8F1FF","#FFF1EB","#223D34")},
            {"#F7F4FF",   Row("#F7F4FF","#2C283D","#F4F2FF","#F6F4FE","#2A283C")},
            {"#FFF2ED",   Row("#FFF2ED","#3D231E","#FFF0EF","#FFF0ED","#412623")},
            {"#FFF5E4",   Row("#FFF5E4","#47351C","#FFF4E4","#FFF4E1","#453421")},
            {"#FFF1DD",   Row("#FFF1DD","#48341F","#FFF2DD","#FFF1DD","#433523")},
            {"#FFF2D9",   Row("#FFF2D9","#49391B","#FFF2D9","#FFF2D9","#46391E")},
            {"#E4DBFC",   Row("#E4DBFC","#604D80","#DED9FF","#E4DBFC","#554A74")},
            {"#E9DFFF",   Row("#E9DFFF","#47385C","#E3DCFF","#E9DFFF","#493C62")},
            {"#FCE2D3",   Row("#FCE2D3","#613726","#CCE1FF","#F9DECF","#2C5245")},
            {"#FFF0E7",   Row("#FFF0E7","#482C22","#E0EEFF","#FFEDE3","#203F36")},
            {"#F9DACB",   Row("#F9DACB","#573021","#BFD8F9","#F8D3C4","#365A4E")},
            {"#FADDCB",   Row("#FADDCB","#633722","#C3DDFD","#FED9C9","#2B5344")},
            {"#E58E47",   Row("#E58E47","#EBA066","#CD8334","#D48642","#E6A369")},

            // Recorder, waveform and statistics
            {"@mic",       Row("#1C1C1B","#FAF8F4","#092F64","#F24B20","#EDF0EF")},
            {"@micInk",    Row("#FFFEFB","#201F1D","#FFFFFF","#FFFFFF","#111517")},
            {"@record",    Row("#F54B22","#F54B22","#145ECB","#F24B20","#99E8C8")},
            {"@onRecord",  Row("#FFFEFB","#FFFEFB","#FFFFFF","#FFFFFF","#111517")},
            {"#55534F",   Row("#55534F","#55534F","#435575","#515457","#495059")},
            {"@wave",      Row("#EF5528","#FF916E","#2A85FF","#343538","#A2E9C9")},
            {"@audio",     Row("#F54B22","#FF875E","#2277E0","#26282B","#9DE8C7")},
            {"@dial",      Row("#F54B22","#FF8055","#2A85FF","#F24B20","#EDF0EF")},
            {"@rim",       Row("#F8F8F6","#272725","#E1EDFE","#FFFFFF","#14171B")},
            {"@dialFace",  Row("#FFFFFF","#222220","#FFFFFF","#FFFFFF","#2A2D32")},
            {"@ticks",     Row("#C5C3BD","#514F4A","#84AFE9","#F24B20","#7D8A91")},
            {"#FAD9CA",   Row("#FAD9CA","#713623","#B0CDF2","#F24B20","#395E51")},
            {"#FFF0E9",   Row("#FFF0E9","#532D23","#DFEDFF","#FFFFFF","#203E36")},
            {"#FF986F",   Row("#FF986F","#E77953","#5099F5","#F24B20","#77BBA4")},
            {"@plot",      Row("#E45023","#FF936E","#266DD6","#242629","#9CE6C8")},
            {"#3BFF6824", Row("#3BFF6824","#3BFF6824","#322E82FA","#17202428","#299CE6C8")},
            {"#00FF6824", Row("#00FF6824","#00FF6824","#002E82FA","#00202428","#009CE6C8")}
        };
        internal static string Color(string value,int id)
            =>palette.TryGetValue(value,out var row)?row[id-Light]:value;
        internal static string Color(string value)=>Color(value,Id);
    }
}
