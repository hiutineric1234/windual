using System;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace HardwareBar
{
    internal sealed partial class Flyout
    {
        internal bool convert;
        int choosing;
        readonly Calculator money=new Calculator{Value="1"};
        string answer,standardSeed;
        string firstCurrency;
        Exchange Fx {get{return features.Exchange;}}
        void RatesChanged()
        {
            if(!closed && page==Item.Calculator && convert)Build();
        }
        void SwitchCalc(bool currency)
        {
            if(convert==currency)return;
            convert=currency;message=null;
            if(convert)
            {
                var standard=features.Calc;
                if(!standard.Error && standard.Value!=standardSeed)
                {
                    if(standard.Value!="0")money.Recall(new Calculator.Entry{Value=standard.Value.TrimEnd('.')});
                    standardSeed=standard.Value;
                }
                Fx.Refresh();
            }
            Build();
        }
        void SwapPair()
        {
            var cfg=features.Config;
            string old=cfg.ConvertFrom;cfg.ConvertFrom=cfg.ConvertTo;cfg.ConvertTo=old;cfg.Save();
            message=null;features.Feedback(FeedbackCue.Open);
        }
        void SetCurrency(string code)
        {
            var cfg=features.Config;
            if((choosing==1 && code==cfg.ConvertTo)||(choosing==2 && code==cfg.ConvertFrom))SwapPair();
            else
            {
                if(choosing==1)cfg.ConvertFrom=code;else cfg.ConvertTo=code;
                cfg.Save();
            }
            Back();
        }
        void CurrencyList()
        {
            Header(choosing==1?"Convert from":"Convert to","\uE8EB");
            if(search==null)
            {
                search=new TextBox{BorderStyle=BorderStyle.None,BackColor=Card,ForeColor=Ink,
                    Font=new Font("Segoe UI",15*scale,GraphicsUnit.Pixel),AccessibleName="Search currency",
                    Bounds=new Rectangle(Px(29),Px(63),Px(298),Px(24))};
                search.TextChanged+=delegate{offset=0;Build();};
                search.KeyDown+=(s,e)=>{
                    if(e.KeyCode==Keys.Enter && firstCurrency!=null)
                    {e.SuppressKeyPress=true;SetCurrency(firstCurrency);}
                };
                Controls.Add(search);
            }
            string query=search.Text.Trim();
            var codes=Exchange.Popular.Concat(Exchange.Names.Keys.OrderBy(x=>x)).Distinct()
                .Where(code=>Exchange.Names.ContainsKey(code) && (Fx.Rates.Count==0 || Fx.Rates.ContainsKey(code)) &&
                    (code.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0 ||
                    Exchange.Names[code].IndexOf(query,StringComparison.CurrentCultureIgnoreCase)>=0))
                .OrderByDescending(x=>x.StartsWith(query,StringComparison.OrdinalIgnoreCase)).ToList();
            firstCurrency=codes.FirstOrDefault();
            Caption(query.Length==0?"Search by code or name":"Results");
            string current=choosing==1?features.Config.ConvertFrom:features.Config.ConvertTo;
            foreach(var code in codes)
                Tile(code+"    "+Exchange.Names[code],code==current?"✓":"",()=>SetCurrency(code),null,code==current);
            if(codes.Count==0)Note("No matching currency.");
            y=Math.Max(y,475);
        }
        void CurrencyChoice(int which,int x,string name)
        {
            parts.Add(new Part{Rect=new Rectangle(x,y,132,40),Hint=(which==1?"From ":"To ")+name,
                Click=p=>{choosing=which;Navigate(Item.Calculator);},Draw=(g,r,h)=>{
                    Fill(g,r,11,h?Bright:Card);
                    Label(g,name,new Rectangle(r.X+17,r.Y,83,r.Height),17,Ink);
                    Symbol(g,"\uE70D",new Rectangle(r.Right-34,r.Y,26,r.Height),12,Blue);
                }});
        }
        void CurrencyKey(string key)
        {
            message=null;
            if(key=="Copy" || key=="Use")
            {
                if(answer==null)return;
                if(key=="Copy")
                {
                    try{Clipboard.SetText(answer);message="Copied";features.Feedback(FeedbackCue.Pin);}
                    catch(System.Runtime.InteropServices.ExternalException){message="Busy";}
                }
                else
                {
                    features.Calc.Recall(new Calculator.Entry{Value=answer});
                    standardSeed=answer;
                    convert=false;features.Feedback(FeedbackCue.Pin);
                }
            }
            else
            {
                money.Press(key);
                if(key=="=" && !money.Error)features.Feedback(FeedbackCue.Pin);
            }
            Build();
        }
        void CurrencyPage()
        {
            var cfg=features.Config;
            CurrencyChoice(1,16,cfg.ConvertFrom);
            CurrencyChoice(2,208,cfg.ConvertTo);
            parts.Add(new Part{Rect=new Rectangle(153,y,50,40),Hint="Swap currencies",Click=p=>SwapPair(),Draw=(g,r,h)=>{
                Fill(g,r,12,h?Bright:Active);Symbol(g,"\uE8AB",r,20,Blue);
            }});
            y+=46;
            string amount=money.Preview,formula=money.Expression;
            decimal factor,input;
            DateTime date;
            bool valid=Fx.Pair(cfg.ConvertFrom,cfg.ConvertTo,out factor,out date);
            answer=null;
            bool number=decimal.TryParse(amount,NumberStyles.Number,CultureInfo.InvariantCulture,out input);
            if(valid && number)
            {
                try{answer=(input*factor).ToString("0.########",CultureInfo.InvariantCulture);}
                catch(OverflowException){}
            }
            string display=answer??(!number?"—":valid?"Out of range":Fx.Loading?"Updating…":"No rate");
            Block(111,(g,r,h)=>{
                Fill(g,r,15,Theme.Mix(Card,Blue,.06f));
                if(formula.Length>0)
                {
                    float size=13;
                    while(size>10 && TextWidth(g,formula,size)>294)size--;
                    Label(g,formula,new Rectangle(r.X+15,r.Y+3,r.Width-30,20),size,Sub,StringAlignment.Far);
                }
                for(int i=0;i<2;i++)
                {
                    string text=i==0?amount:display;
                    float size=i==0?22:27;
                    while(size>11 && TextWidth(g,text,size)>236)size--;
                    int top=i==1?58:formula.Length>0?20:0,height=i==1?52:58-top;
                    Label(g,i==0?cfg.ConvertFrom:cfg.ConvertTo,new Rectangle(r.Left+16,r.Y+top,52,height),13,Sub);
                    Label(g,text,new Rectangle(r.X+65,r.Y+top,244,height),size,i==0?(number?Ink:Gold):Blue,StringAlignment.Far);
                }
                Fill(g,new Rectangle(r.X+15,r.Y+57,r.Width-30,1),1,Line);
            });
            parts.Last().Hint=formula.Length>0?formula+"   "+amount:amount;
            string rate=valid?"1 "+cfg.ConvertFrom+" ≈ "+factor.ToString("0.########",CultureInfo.InvariantCulture)+" "+cfg.ConvertTo:
                Fx.Loading?"Getting reference rates…":"Rate unavailable. Refresh to retry.";
            string stamp=(valid?date.ToString("yyyy-MM-dd")+"   ·   ":"")+(Fx.Offline?"Offline   ·   ":"")+"Frankfurter";
            Block(55,(g,r,h)=>{
                Label(g,rate,new Rectangle(r.X+2,r.Y+3,278,28),13,Ink);
                Label(g,stamp,new Rectangle(r.X+2,r.Y+27,278,25),12,Sub);
                Fill(g,new Rectangle(r.Right-41,r.Y+9,40,40),10,h?Bright:Card);
                Symbol(g,"\uE72C",new Rectangle(r.Right-41,r.Y+9,40,40),16,Fx.Loading?Sub:Blue);
            },p=>{if(p.X>Body-48)Fx.Refresh(true);});
            parts.Last().Hint="Refresh reference rates";
            NumberPad(46);
            for(int i=0;i<2;i++)
            {
                bool copy=i==0;
                var button=new Part{Rect=new Rectangle(16+i*166,y,158,38),Hint=copy?"Copy converted amount":"Use result in Calculator",
                    Draw=(g,r,h)=>{
                        bool enabled=answer!=null;
                        Fill(g,r,10,enabled && h?Bright:Card);
                        Symbol(g,copy?"\uE8C8":"\uE8EF",new Rectangle(r.X+9,r.Y,30,r.Height),15,enabled?Blue:Sub);
                        Label(g,copy?message??"Copy result":"Use result",new Rectangle(r.X+40,r.Y,115,r.Height),13,enabled?Ink:Sub);
                    }};
                if(answer!=null)button.Click=p=>CurrencyKey(copy?"Copy":"Use");
                parts.Add(button);
            }
            y+=39;
        }
    }
}
