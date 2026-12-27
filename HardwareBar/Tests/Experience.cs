using System;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.IO;
using System.Collections.Generic;
using System.Windows.Forms;
using HardwareBar;

internal static class Experience
{
    static void Check(bool value,string msg)
    {
        if(!value)throw new Exception(msg);
        Console.WriteLine("PASS  "+msg);
    }

    static string Compute(params string[] inputs)
    {
        var model=new Calculator();
        foreach(string key in inputs)model.Press(key);
        return model.Value;
    }
    internal static void Tests(string folder)
    {
        Check(Compute("1","2",".","5","×","4","=")=="50" && Compute("1",".","5","+","2","=","=")=="5.5",
            "Decimal input and repeat equals");
        Check(Compute("2","0","0","+","1","0","%","=")=="220" &&
            Compute("1","0","0","×","2","5","%","=")=="25","Calculator percentages");
        Check(Compute("2","÷","0","=")=="Cannot divide by zero" &&
            Compute("2","÷","0","=","6","±","+","4","=")=="-2","Error recovery and signed arithmetic");
        var calculator=new Calculator();
        for(int i=0;i<20;i++)foreach(string key in new[]{"AC","2","+","3","="})calculator.Press(key);
        Check(calculator.History.Count==12 && calculator.History.All(c=>c.Value=="5"),"Bounded calculation history");
        var cfg=new Settings {OutputA="alpha",OutputB="beta",Motion=1,InterfaceLevel=0,ConvertFrom="JPY",ConvertTo="HKD"};
        var saved=Settings.ParseLines(cfg.ToLines());
        Check(saved.OutputA=="alpha" && saved.OutputB=="beta" && saved.InterfaceLevel==0 &&
            saved.Motion==1 && saved.ConvertTo=="HKD" && saved.ConvertFrom=="JPY","Persistent motion, sound, output pair and currencies");
        var old=Settings.ParseLines(cfg.ToLines().Take(25).ToArray());
        Check(!OutputSwitch.Enabled(old) && old.Motion==2 && old.InterfaceLevel==30,"Legacy settings migration");
        var outputs=new List<AudioDevices.Device>{
            new AudioDevices.Device{Name="Speakers",Id="alpha",Current=true},
            new AudioDevices.Device{Name="Headphones",Id="beta"},
            new AudioDevices.Device{Name="Monitor",Id="other"}};
        int writes=0;
        Func<string,bool> select=id=>{writes++;foreach(var o in outputs)o.Current=o.Id==id;return true;};
        Check(OutputSwitch.Toggle("alpha","beta",()=>outputs,select).EndsWith("Headphones") &&
            OutputSwitch.Toggle("alpha","beta",()=>outputs,select).EndsWith("Speakers") && writes==2,
            "Simulated one-click switching in both directions");
        outputs.RemoveAt(1);
        Check(OutputSwitch.Toggle("alpha","beta",()=>outputs,select).StartsWith("Output unavailable") &&
            OutputSwitch.Next("alpha","alpha",outputs)==null && writes==2,"Disconnected device cannot change active output");
        var book=new Exchange {Rates=Exchange.Parse(SampleCsv)};
        decimal rate;DateTime date;
        Check(book.Pair("EUR","HKD",out rate,out date) && rate==9.75m && date==new DateTime(2024,5,6) &&
            book.Pair("HKD","EUR",out rate,out date) && Math.Abs(rate*9.75m-1)<.00000001m,"Cross rates, inversion, and older quote date");
        Check(!book.Pair("EUR","JPY",out rate,out date) && Exchange.Parse("Bad input").Count==0,
            "Invalid and zero rates are rejected");
        foreach(FeedbackCue cue in Enum.GetValues(typeof(FeedbackCue)))
        {
            var quiet=FeedbackPlayer.Sample(cue,0);var sample=FeedbackPlayer.Sample(cue,30);
            Check(quiet.Skip(44).All(v=>v==0) && sample.Skip(44).Any(v=>v!=0) && sample.Length<48000,
                "Short interface effect and mute "+cue);
        }
        Check(Playing.Stamp(3662)=="1:01:02" && Playing.Stamp(95)=="1:35" &&
            new Playing{Duration=22,Position=29}.At==22 && new Playing{Duration=22,Position=-3}.At==0,
            "Music time display and position range");
        var file=Path.Combine(folder,"new-tools.txt");
        ShortcutStore.Write(file,new[]{new HardwareBar.Shortcut(Item.Music),new HardwareBar.Shortcut(Item.Calculator)});
        Check(ShortcutStore.Read(file).Select(x=>x.Tool).SequenceEqual(new[]{Item.Music,Item.Calculator}),
            "Music and Calculator pins survive restart");
        Flyout.VerifyExperience(folder);
        Check(true,"Panel controls, calculator keyboard, currency display, media controls and right-edge placement");
    }
    internal const string SampleCsv="date,base,quote,rate\n2024-05-06,USD,EUR,0.8\n2024-05-07,USD,HKD,7.8\n2024-05-06,USD,JPY,0\n";
}

namespace HardwareBar
{
    internal sealed partial class Flyout
    {
        // Simulated 200% monitors can exceed the real desktop size on a
        // small remote display. Assert both the logical fit and the exact
        // Windows-imposed height and scroll range for that case.
        bool FitsTestPage()
        {
            int target=Px(y+10);
            int available=Math.Min(target,SystemInformation.MaxWindowTrackSize.Height);
            return y+10<=600 && Height==available &&
                maxScroll==Math.Max(0,(int)Math.Ceiling((target-available)/scale));
        }
        internal void TestCurrencyMath()
        {
            foreach(Keys key in new[]{Keys.Delete,Keys.D1,Keys.D5,Keys.Add,Keys.D5,Keys.Enter,Keys.Multiply,Keys.D3,Keys.Enter})
                if(!CalculatorInput(key))throw new Exception("Calculator key was not recognized");
            if(!convert || money.Value!="60" || money.Expression!="20 × 3 =")throw new Exception("Currency arithmetic failed");
        }
        internal static void VerifyExperience(string output)
        {
            var theme=Theme.Current;
            var cfg=new Settings{Background=4,Accent=3,ConvertFrom="USD",ConvertTo="HKD",OutputA="a",OutputB="b"};
            var source=new Reading{Cpu=29,Ram=12,Total=32,Gpu=34,Heat=46,Down=850125,Up=59122,Level=52};
            var pins=ToolPicker.All.Select(t=>new Shortcut(t.Kind)).ToList();
            Theme.Current=cfg;
            try
            {
                var area=new Rectangle(-780,-1440,2478,1440);
                var bar=new Rectangle(area.Right,area.Top,82,1440);
                foreach(var scale in new[]{1f,1.5f,2f})
                {
                    var anchor=new PanelAnchor(bar,new Rectangle(bar.Left,-730,82,35),BarEdge.Right,area,scale);
                    string key=(int)(scale*100)+"";
                    using(var features=new BarTools(cfg))
                    {
                        using(var c=new Flyout(anchor,Item.Calculator,()=>source,true,pins,IntPtr.Zero,features))
                        {
                            foreach(Keys k in new[]{Keys.NumPad1,Keys.D2,Keys.Multiply,Keys.D3,Keys.Enter})
                                if(!c.CalculatorInput(k))throw new Exception("Key not handled");
                            if(features.Calc.Value!="36" || c.CalculatorInput(Keys.LWin))throw new Exception("Keyboard input");
                            c.Picture(Path.Combine(output,"Calc"+key));
                            c.ClickRow("History");
                            if(!c.calcHistory)throw new Exception("Calculator history button");
                            c.ClickBack();
                            features.Exchange.Rates=Exchange.Parse(Experience.SampleCsv);
                            c.convert=true;c.Build();
                            foreach(Keys k in new[]{Keys.NumPad8,Keys.NumPad0,Keys.Add,Keys.D2,Keys.D0})
                                if(!c.CalculatorInput(k))throw new Exception("Currency keyboard");
                            if(c.answer!="780" || c.money.Preview!="100" || c.money.Expression!="80 + 20" ||
                                c.money.History.Count!=0 || !c.FitsTestPage() || !area.Contains(c.Bounds))throw new Exception("Currency subtotal");
                            c.ClickRow("=");
                            if(!c.convert || c.money.Value!="100" || c.answer!="780" || c.money.History.Count!=1)
                                throw new Exception("Currency equals should keep the currency page open");
                            c.Picture(Path.Combine(output,"Currency"+key));
                            c.ClickRow("From USD");
                            if(c.choosing!=1 || c.search==null)throw new Exception("Currency picker");
                            c.search.Text="Hong Kong";
                            if(c.firstCurrency!="HKD")throw new Exception("Currency filter");
                            c.ClickBack();
                            c.CurrencyKey("Use");
                            if(features.Calc.Value!="780" || c.convert)throw new Exception("Use converted value");
                            c.convert=true;c.Build();
                            foreach(var k in new[]{"AC","2","0","0","−","1","0","%","=","÷","2","=","×","1",".","5","="})c.ClickRow(k);
                            if(c.money.Value!="135" || c.answer!="1053" || features.Calc.Value!="780")
                                throw new Exception("Currency discount, division, decimal multiplication and independent standard value");
                            foreach(var k in new[]{"÷","0"})c.CurrencyKey(k);
                            if(c.answer!=null || c.parts.Any(p=>p.Hint=="Use result in Calculator" && p.Click!=null))
                                throw new Exception("Invalid subtotal must disable result actions");
                            c.CalculatorInput(Keys.Return);c.CalculatorInput(Keys.D3);
                            if(c.answer!="23.4" || c.money.Error || !c.convert)throw new Exception("Currency recovery after zero divisor");
                        }
                        using(var music=new Flyout(anchor,Item.Music,()=>source,true,pins,IntPtr.Zero,features))
                        {
                            var item=new Playing{Title="Afternoon light",Source="Media Player",Artist="Demo track",
                                Duration=215,Position=86,Active=true,CanPause=true,CanNext=true,CanPrevious=true,CanSeek=true};
                            music.library.Selected=item;music.library.Apps.Add(item);
                            music.Build();music.Picture(Path.Combine(output,"Music"+key));
                            if(!area.Contains(music.Bounds) || music.parts.Count(p=>p.Hint=="Pause" && p.Click!=null)!=1)
                                throw new Exception("Music transport");
                            item.CanNext=false;item.CanSeek=false;music.Build();
                            if(music.parts.Any(p=>p.Drag!=null || (p.Hint=="Next" && p.Click!=null)))
                                throw new Exception("Unsupported transport controls");
                        }
                        using(var sound=new Flyout(anchor,Item.Sound,()=>source,true,pins,IntPtr.Zero,features))
                        {
                            sound.Fixtures();sound.outputs[0].Id="a";sound.outputs[1].Id="b";
                            sound.Build();sound.Picture(Path.Combine(output,"Output"+key));
                            sound.outputA="a";sound.outputB="b";sound.audioView=AudioView.Pair;
                            sound.history.Push(Item.Sound);sound.Build();
                            sound.Picture(Path.Combine(output,"QuickSwitch"+key));
                        }
                        using(var style=new Flyout(anchor,Item.Appearance,()=>source,true,pins,IntPtr.Zero,features))
                        {
                            style.effectsPage=true;style.Build();style.Picture(Path.Combine(output,"Effects"+key));
                        }
                    }
                }
                var strip=new Strip(cfg.Hidden,true,BarEdge.Right,1694,BarAlignment.Split,pins);
                using(var image=new Bitmap(82,1440))
                using(var graphics=Graphics.FromImage(image))
                {
                    strip.Draw(graphics,source,.85f,Item.Sound,null,Item.Display,.85f,Item.None,k=>k==Item.Music);
                    image.Save(Path.Combine(output,"SideNew.png"));
                }
            }
            finally{Theme.Current=theme;}
        }
    }
}
