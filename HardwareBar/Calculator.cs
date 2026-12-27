using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace HardwareBar
{
    internal sealed class Calculator
    {
        internal sealed class Entry { public string Formula,Value; }
        internal readonly List<Entry> History=new List<Entry>();
        internal string Value="0",Formula="";
        internal bool Error;
        string op,again;
        decimal saved,last;
        bool fresh=true;
        static string Format(decimal v){return v.ToString("0.############################",CultureInfo.InvariantCulture);}
        decimal Number {get{return decimal.Parse(Value,NumberStyles.Number,CultureInfo.InvariantCulture);}}
        internal void Recall(Entry entry){Clear();Value=entry.Value;}
        void Clear(){Value="0";Formula="";Error=false;op=again=null;fresh=true;saved=last=0;}
        static decimal Compute(decimal a,string operation,decimal b)
        {
            switch(operation)
            {
                case "+":return a+b;
                case "−":return a-b;
                case "×":return a*b;
                default:return a/b;
            }
        }
        // Show a pending currency subtotal without committing a history entry
        // or changing what the next digit, operator or equals key will do.
        internal string Expression { get {return op!=null && !fresh?Formula+" "+Value:Formula;} }
        internal string Preview
        {
            get
            {
                if(op==null || fresh || Error)return Value;
                try{return Format(Compute(saved,op,Number));}
                catch(DivideByZeroException){return "Cannot divide by zero";}
                catch(ArithmeticException){return "Out of range";}
                catch(FormatException){return "Invalid number";}
            }
        }
        void Result(decimal a,string operation,decimal b)
        {
            decimal result=Compute(a,operation,b);
            Formula=Format(a)+" "+operation+" "+Format(b)+" =";
            Value=Format(result);fresh=true;again=operation;last=b;op=null;
            History.Insert(0,new Entry{Formula=Formula,Value=Value});
            if(History.Count>12)History.RemoveAt(12);
        }
        internal void Press(string key)
        {
            if(key=="AC"){Clear();return;}
            if(Error)Clear();
            try
            {
                if(key.Length==1 && (char.IsDigit(key[0]) || key=="."))
                {
                    if(fresh)
                    {
                        Value="0";fresh=false;again=null;
                        if(op==null)Formula="";
                    }
                    if(key=="."){if(!Value.Contains("."))Value+=".";return;}
                    if(Value.Count(char.IsDigit)>=18)return;
                    if(Value=="0" || Value=="-0")Value=Value.Substring(0,Value.Length-1);
                    Value+=key;return;
                }
                if(key=="⌫")
                {
                    if(fresh && op!=null)return;
                    if(fresh){Formula="";again=null;fresh=false;}
                    Value=Value.Length>1?Value.Substring(0,Value.Length-1):"0";
                    if(Value=="-")Value="0";return;
                }
                if(key=="±")
                {
                    if(fresh && op!=null)Value="0";
                    if(op==null)Formula="";
                    Value=Value.StartsWith("-")?Value.Substring(1):"-"+Value;
                    again=null;fresh=false;return;
                }
                decimal n=Number;
                if(key=="%")
                {
                    if(op=="+" || op=="−")n=saved*(n/100);else n/=100;
                    Value=Format(n);fresh=false;again=null;
                    if(op==null)Formula="";
                    return;
                }
                if(key=="=")
                {
                    if(op!=null)Result(saved,op,n);
                    else if(again!=null)Result(n,again,last);
                    return;
                }
                if(!new[]{"+","−","×","÷"}.Contains(key))return;
                if(op!=null && !fresh)Result(saved,op,n);
                saved=Number;op=key;again=null;fresh=true;
                Formula=Format(saved)+" "+op;
            }
            catch(ArithmeticException ex)
            {
                Clear();Error=true;Value=ex is DivideByZeroException?"Cannot divide by zero":"Out of range";
            }
            catch(FormatException){Clear();Error=true;Value="Invalid number";}
        }
    }

    internal sealed partial class Flyout
    {
        bool calcHistory;
        static readonly string[] calcKeys={"AC","⌫","%","÷","7","8","9","×","4","5","6","−","1","2","3","+","±","0",".","="};
        void CalcKey(string key)
        {
            if(convert){CurrencyKey(key);return;}
            message=null;
            features.Calc.Press(key);
            if(key=="=" && !features.Calc.Error)features.Feedback(FeedbackCue.Pin);
            Build();
        }
        void CopyValue()
        {
            if(features.Calc.Error)return;
            try
            {
                Clipboard.SetText(features.Calc.Value);
                message="Copied";features.Feedback(FeedbackCue.Pin);
            }
            catch(System.Runtime.InteropServices.ExternalException){message="Clipboard busy";}
            Build();
        }
        bool CalculatorInput(Keys key)
        {
            if(calcHistory || choosing!=0)return false;
            if(key==(Keys.Control|Keys.C)){if(convert)CurrencyKey("Copy");else CopyValue();return true;}
            if(key>=Keys.D0 && key<=Keys.D9){CalcKey(((int)(key-Keys.D0)).ToString());return true;}
            if(key>=Keys.NumPad0 && key<=Keys.NumPad9){CalcKey(((int)(key-Keys.NumPad0)).ToString());return true;}
            switch(key)
            {
                case Keys.C:case Keys.Delete:CalcKey("AC");break;
                case Keys.Back:CalcKey("⌫");break;
                case Keys.Add:case Keys.Shift|Keys.Oemplus:CalcKey("+");break;
                case Keys.Subtract:case Keys.OemMinus:CalcKey("−");break;
                case Keys.Multiply:case Keys.Shift|Keys.D8:CalcKey("×");break;
                case Keys.Divide:case Keys.OemQuestion:CalcKey("÷");break;
                case Keys.Decimal:case Keys.OemPeriod:case Keys.Oemcomma:CalcKey(".");break;
                case Keys.Shift|Keys.D5:CalcKey("%");break;
                case Keys.Return:case Keys.Oemplus:CalcKey("=");break;
                default:return false;
            }
            return true;
        }
        void CalculatorPage()
        {
            if(choosing!=0){CurrencyList();return;}
            var calc=features.Calc;
            if(calcHistory)
            {
                Header("History","\uE81C");
                if(calc.History.Count==0)Note("Completed calculations will appear here until you exit Hardware Bar.");
                else
                {
                    Tile("Clear history","",()=>{calc.History.Clear();offset=0;},null,false,"\uE74D");
                    foreach(var entry in calc.History)
                        Tile(entry.Value,"›",()=>{calc.Recall(entry);Back();},entry.Formula,false,"\uE8EF");
                }
                return;
            }
            Header("Calculator","\uE8EF");
            Choices(new[]{"Standard","Currency"},convert?1:0,i=>SwitchCalc(i==1),37);
            if(convert){CurrencyPage();return;}
            y+=2;
            Block(101,(g,r,h)=>{
                Fill(g,r,15,Theme.Mix(Card,Blue,.055f));
                var area=Rectangle.Inflate(r,-14,0);
                string value=calc.Value;
                float size=calc.Error?21:37;
                while(size>13 && TextWidth(g,value,size)>area.Width)size--;
                Label(g,calc.Formula.Length>0?calc.Formula:"",new Rectangle(area.X,r.Y+8,area.Width,26),14,Sub,StringAlignment.Far);
                Label(g,value,new Rectangle(area.X,r.Y+33,area.Width,58),size,calc.Error?Gold:Ink,StringAlignment.Far);
            });
            y+=10;
            NumberPad(58);
            y+=2;
            CalculatorActions();
        }
        void NumberPad(int step)
        {
            for(int i=0;i<calcKeys.Length;i++)
            {
                var key=calcKeys[i];int col=i%4,row=i/4;
                var r=new Rectangle(16+col*83,y+row*step,75,step-7);
                bool op=col==3,eq=key=="=";
                parts.Add(new Part{Rect=r,Hint=key,Click=p=>CalcKey(key),Draw=(g,box,h)=>{
                    Color bg=eq?Blue:op?Theme.Mix(Card,Blue,.17f):row==0?Theme.Mix(Card,Sub,.11f):Card;
                    Fill(g,box,12,h?Theme.Mix(bg,Ink,.12f):bg);
                    if(key=="⌫")Symbol(g,"\uE750",box,19,Sub);
                    else Label(g,key,box,op?23:row==0?16:20,eq?Strip.Base:op || key=="AC"?Blue:Ink,StringAlignment.Center);
                }});
            }
            y+=5*step;
        }
        void CalculatorActions()
        {
            y+=40;
            for(int i=0;i<2;i++)
            {
                int n=i;
                parts.Add(new Part{Rect=new Rectangle(16+n*166,y-40,158,38),Hint=n==0?"History":"Copy result",
                    Click=p=>{if(n==0){calcHistory=true;Navigate(Item.Calculator);}else CopyValue();},
                    Draw=(g,r,h)=>{
                        Fill(g,r,10,h?Bright:Card);
                        Symbol(g,n==0?"\uE81C":"\uE8C8",new Rectangle(r.X+9,r.Y,30,r.Height),15,Blue);
                        Label(g,n==0?"History":message??"Copy result",new Rectangle(r.X+40,r.Y,115,r.Height),13,Ink);
                    }});
            }
        }
    }
}
