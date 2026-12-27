using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading.Tasks;

namespace HardwareBar
{
    internal sealed class Exchange
    {
        internal sealed class Quote { public decimal Rate;public DateTime Date; }
        internal static readonly Dictionary<string,string> Names=CurrencyNames();
        internal static readonly string[] Popular={"USD","HKD","CNY","JPY","TWD","EUR","GBP","KRW","SGD","AUD","CAD","THB","MOP","MYR","NZD","CHF"};
        const string Address="https://api.frankfurter.dev/v2/rates.csv?base=USD";
        internal static readonly string Cache=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"HardwareBar","rates.csv");
        internal Dictionary<string,Quote> Rates=new Dictionary<string,Quote>();
        internal bool Loading,Offline;
        internal event Action Changed;
        DateTime checkedAt;
        static Dictionary<string,string> CurrencyNames()
        {
            var map=new Dictionary<string,string>(StringComparer.Ordinal);
            foreach(var ci in CultureInfo.GetCultures(CultureTypes.SpecificCultures))
            {
                try
                {
                    var r=new RegionInfo(ci.Name);
                    if(r.ISOCurrencySymbol.Length==3 && r.ISOCurrencySymbol!="XXX")map[r.ISOCurrencySymbol]=r.CurrencyEnglishName;
                }catch(ArgumentException){}
            }
            map["USD"]="US dollar";map["HKD"]="Hong Kong dollar";map["CNY"]="Chinese yuan";
            map["TWD"]="New Taiwan dollar";map["GBP"]="British pound";map["EUR"]="Euro";
            map["JPY"]="Japanese yen";map["MOP"]="Macanese pataca";map["KRW"]="South Korean won";
            return map;
        }
        internal static string RegionDefault()
        {
            try
            {
                string s=RegionInfo.CurrentRegion.ISOCurrencySymbol;
                if(s!="USD" && Names.ContainsKey(s))return s;
            }catch(ArgumentException){}
            return "EUR";
        }
        internal static Dictionary<string,Quote> Parse(string csv)
        {
            var data=new Dictionary<string,Quote>();
            if(String.IsNullOrWhiteSpace(csv) || csv.Length>262144)return data;
            foreach(string row in csv.Split('\n'))
            {
                string[] fields=row.Trim().Split(',');
                DateTime date;decimal rate;
                if(fields.Length!=4 || fields[1]!="USD" || !Names.ContainsKey(fields[2]) ||
                    fields[2]=="USD" || !DateTime.TryParseExact(fields[0],"yyyy-MM-dd",CultureInfo.InvariantCulture,
                        DateTimeStyles.None,out date) || date>DateTime.UtcNow.Date.AddDays(1) ||
                    !decimal.TryParse(fields[3],NumberStyles.Float,CultureInfo.InvariantCulture,out rate) ||
                    rate<.0000001m || rate>100000000m)continue;
                data[fields[2]]=new Quote{Rate=rate,Date=date};
            }
            if(data.Count>0)data["USD"]=new Quote{Rate=1,Date=data.Values.Max(q=>q.Date)};
            return data;
        }
        internal bool Pair(string from,string to,out decimal rate,out DateTime date)
        {
            rate=0;date=DateTime.MinValue;
            Quote left,right;
            if(!Rates.TryGetValue(from,out left) || !Rates.TryGetValue(to,out right))return false;
            rate=right.Rate/left.Rate;
            date=left.Date<right.Date?left.Date:right.Date;
            return true;
        }
        internal static string Download()
        {
            var req=(HttpWebRequest)WebRequest.Create(Address);
            req.Timeout=req.ReadWriteTimeout=8000;req.AllowAutoRedirect=false;
            req.UserAgent="HardwareBar/1.0";req.AutomaticDecompression=DecompressionMethods.GZip|DecompressionMethods.Deflate;
            using(var response=(HttpWebResponse)req.GetResponse())
            using(var reader=new StreamReader(response.GetResponseStream(),Encoding.UTF8))
            {
                if(response.StatusCode!=HttpStatusCode.OK || response.ContentLength>262144)
                    throw new InvalidDataException();
                var buffer=new char[262145];
                int n=reader.ReadBlock(buffer,0,buffer.Length);
                if(n>=buffer.Length)throw new InvalidDataException();
                return new string(buffer,0,n);
            }
        }
        static void Store(string csv)
        {
            string tmp=Cache+"."+Guid.NewGuid().ToString("N")+".tmp";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Cache));
                File.WriteAllText(tmp,csv,new UTF8Encoding(false));
                if(File.Exists(Cache))File.Replace(tmp,Cache,null);else File.Move(tmp,Cache);
            }
            finally{if(File.Exists(tmp))File.Delete(tmp);}
        }
        public async void Refresh(bool force=false)
        {
            if(Loading)return;
            if(Rates.Count==0)
            {
                try
                {
                    var file=new FileInfo(Cache);
                    if(file.Exists && file.Length<262144)
                    {
                        Rates=Parse(File.ReadAllText(Cache));
                        if(Rates.Count>1)checkedAt=file.LastWriteTimeUtc;
                    }
                }catch(Exception){}
            }
            var age=DateTime.UtcNow-checkedAt;
            if(!force && !Offline && Rates.Count>1 && age.TotalMinutes>=0 && age.TotalMinutes<60)
            {if(Changed!=null)Changed();return;}
            Loading=true;
            if(Changed!=null)Changed();
            try
            {
                var data=await Task.Run(()=>{
                    var csv=Download();var table=Parse(csv);
                    if(table.Count<10 || !table.ContainsKey("EUR"))throw new InvalidDataException();
                    try{Store(csv);}catch(IOException){}catch(UnauthorizedAccessException){}
                    return table;
                });
                Rates=data;checkedAt=DateTime.UtcNow;Offline=false;
            }
            catch(Exception){Offline=true;}
            finally{Loading=false;if(Changed!=null)Changed();}
        }
    }
}
