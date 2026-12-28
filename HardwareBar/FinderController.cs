using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

namespace HardwareBar
{
    internal sealed partial class Controller
    {
        AppFinder finder;
        FoundApp[] searchIndex;
        DateTime indexed;
        bool indexing;
        int finderEpoch;
        string pendingFrequent;
        DateTime pendingSince;

        void CloseFinder()
        {
            var old=finder;
            if(old!=null && !old.IsDisposed)old.Close();
        }
        void ToggleFinder(Toolbar bar)
        {
            if(disposed || shelfLocked || bar.IsDisposed)return;
            bool same=finder!=null && finder.Source==bar;
            ClosePanel();
            if(same)return;
            ShowFinder(bar,null);
        }
        void ShowFinder(Toolbar bar,string term,Screen display=null)
        {
            if(menu!=null && menu.Visible)menu.Close();
            var screen=display??bar.Target;
            var names=desktopLink!=null?desktopLink.Suggest(true):recommended;
            var window=new AppFinder(bar,screen.WorkingArea,Host.DpiScale(screen),Pins,
                searchIndex,windowList,knownPrograms,names);
            finder=window;
            if(!String.IsNullOrWhiteSpace(term)){window.Query.Text=term;window.Query.SelectAll();}
            window.Launch=entry=>{
                bool ok=entry.Open();
                if(ok)scanStarted=0;
                else indexed=DateTime.MinValue;
                return ok;
            };
            window.FormClosed+=delegate{
                if(finder==window)finder=null;
                if(!bar.IsDisposed)bar.Invalidate();
            };
            window.Show();
            if(window.IsDisposed)return;
            window.Activate();window.Query.Focus();bar.Invalidate();
            LoadFinder();
        }
        int AvailableFrequent(string[] names)
        {
            if(shelfLocked || disposed || searchIndex==null || names.Length==0)return -1;
            var catalog=new FinderCatalog(Pins,searchIndex,windowList,knownPrograms,names);
            int mask=0;
            for(int i=0;i<names.Length;i++)if(catalog.Frequent(names[i])!=null)mask|=1<<i;
            return mask;
        }
        void OpenFrequentApp(string name)
        {
            if(disposed || shelfLocked || bars.Count==0)return;
            if(searchIndex==null)
            {
                pendingFrequent=name;pendingSince=DateTime.UtcNow;LoadFinder();return;
            }
            OpenResolved(name,windowList);
        }
        void OpenResolved(string name,IEnumerable<AppWindow> live)
        {
            if(disposed || shelfLocked || bars.Count==0)return;
            var catalog=new FinderCatalog(Pins,searchIndex??new FoundApp[0],live,knownPrograms,new[]{name});
            var app=catalog.Frequent(name);
            try
            {
                if(app!=null && app.Open()){scanStarted=0;return;}
            }
            catch(Exception){indexed=DateTime.MinValue;}
            // A removed, ambiguous or unsupported app must never start a
            // guessed executable. Offer its name for manual selection.
            var where=Screen.FromPoint(Cursor.Position);
            var bar=bars.FirstOrDefault(b=>b.Target.DeviceName==where.DeviceName)??bars.First();
            ClosePanel();ShowFinder(bar,name,where);
        }
        void LoadFinder()
        {
            if(indexing || disposed || shelfLocked)return;
            bool rebuild=searchIndex==null || (DateTime.UtcNow-indexed).TotalSeconds>45;
            var last=searchIndex;
            int epoch=finderEpoch;
            indexing=true;
            FinderThread.Start(delegate{
                var apps=last;
                List<AppWindow> live=null;
                try{live=AppWindows.Scan();}catch(Exception){}
                if(rebuild)try{apps=FinderCatalog.Read();}catch(Exception){}
                try
                {
                    dispatcher.BeginInvoke((Action)delegate{
                        if(disposed || epoch!=finderEpoch)return;
                        indexing=false;
                        if(shelfLocked)return;
                        if(apps!=null && rebuild){searchIndex=apps;indexed=DateTime.UtcNow;RememberCatalog();}
                        if(finder!=null && !finder.IsDisposed)
                            finder.SetCatalog(apps??new FoundApp[0],(live??windowList.ToList()).ToArray());
                        if(pendingFrequent!=null)
                        {
                            string name=pendingFrequent;pendingFrequent=null;
                            if((DateTime.UtcNow-pendingSince).TotalSeconds<4)OpenResolved(name,live??windowList.ToList());
                        }
                    });
                }
                catch(InvalidOperationException){}
            });
        }
        void ClearFinder()
        {
            CloseFinder();finderEpoch++;indexing=false;searchIndex=null;pendingFrequent=null;
        }
    }
}
