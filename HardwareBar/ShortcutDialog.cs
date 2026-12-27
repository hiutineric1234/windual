using System;
using System.Drawing;
using System.Windows.Forms;

namespace HardwareBar
{
    internal sealed class ShortcutDialog : Form
    {
        public string LabelText { get; private set; }
        public string TargetText { get; private set; }

        const int W=454, H=340;
        readonly float scale;
        readonly TextBox nameBox, targetBox;
        readonly Label hint;
        readonly Font body, title;
        static readonly Color Ink=Color.FromArgb(240,246,255), Blue=Color.FromArgb(113,195,255),
            Muted=Color.FromArgb(176,196,219), Slate=Color.FromArgb(26,43,63);
        const string Help="Choose an app, trusted script, file, folder or web address.";

        public ShortcutDialog(string initialLabel,string initialTarget,Point anchor)
        {
            bool editing=!String.IsNullOrWhiteSpace(initialTarget);
            var screen=Screen.FromPoint(anchor);
            var area=screen.WorkingArea;
            scale=Math.Min(Host.DpiScale(screen),Math.Min((float)area.Width/W,(float)area.Height/H));
            AutoScaleMode=AutoScaleMode.None;
            FormBorderStyle=FormBorderStyle.None;
            StartPosition=FormStartPosition.Manual;
            ShowInTaskbar=false;
            TopMost=true;
            BackColor=Color.FromArgb(12,21,34);
            ForeColor=Ink;
            Text=editing?"Edit shortcut":"Add shortcut";
            body=new Font("Segoe UI",13*scale,GraphicsUnit.Pixel);
            title=new Font("Segoe UI Semibold",19*scale,GraphicsUnit.Pixel);
            Font=body;
            int width=P(W), height=P(H);
            int x=anchor.X-width/2, y=anchor.Y+P(26);
            if (y+height>area.Bottom) y=anchor.Y-P(26)-height;
            Bounds=new Rectangle(Math.Max(area.Left,Math.Min(x,area.Right-width)),
                Math.Max(area.Top,Math.Min(y,area.Bottom-height)),width,height);

            Caption(Text,17,30,Ink).Font=title;
            Caption("Name",58,21,Ink).Width=P(55);
            var optional=Caption("Leave blank for an automatic name",58,21,Muted);
            optional.Left=P(83); optional.Width=P(W-105);
            nameBox=Field(83,"Name",initialLabel);
            Caption("Target",129,21,Ink);
            targetBox=Field(154,"Target",initialTarget);
            hint=Caption(Help,193,39,Muted);
            hint.TextAlign=ContentAlignment.TopLeft;
            targetBox.TextChanged+=delegate { hint.Text=Help; hint.ForeColor=Muted; };
            ActionButton("App, file or shortcut…",22,234,174,false).Click+=ChooseFile;
            ActionButton("Folder…",205,234,94,false).Click+=ChooseFolder;
            var cancel=ActionButton("Cancel",222,287,96,false);
            cancel.DialogResult=DialogResult.Cancel;
            CancelButton=cancel;
            var submit=ActionButton(editing?"Save":"Add",328,287,104,true);
            submit.Click+=Submit;
            AcceptButton=submit;
            ActiveControl=editing?nameBox:targetBox;
        }

        int P(int x) { return (int)Math.Round(x*scale); }
        Label Caption(string text,int y,int h,Color ink)
        {
            var label=new Label { Text=text, ForeColor=ink, UseMnemonic=false,
                TextAlign=ContentAlignment.MiddleLeft, Bounds=new Rectangle(P(22),P(y),P(W-44),P(h)) };
            Controls.Add(label);
            return label;
        }
        TextBox Field(int y,string field,string value)
        {
            var panel=new Panel { BackColor=Slate, Bounds=new Rectangle(P(22),P(y),P(W-44),P(35)) };
            var box=new TextBox { BorderStyle=BorderStyle.None, Font=body, BackColor=Slate,
                ForeColor=Ink, AccessibleName=field, Text=value??"", Left=P(10), Width=P(W-64) };
            box.Top=(panel.Height-box.PreferredHeight)/2;
            panel.Controls.Add(box);
            panel.Click+=delegate { box.Focus(); };
            panel.Paint+=delegate(object sender,PaintEventArgs e) {
                using (var pen=new Pen(box.Focused?Blue:Color.FromArgb(55,76,101),scale))
                    e.Graphics.DrawRectangle(pen,0,0,panel.Width-1,panel.Height-1);
            };
            box.GotFocus+=delegate { panel.Invalidate(); };
            box.LostFocus+=delegate { panel.Invalidate(); };
            Controls.Add(panel);
            return box;
        }
        Button ActionButton(string text,int x,int y,int width,bool primary)
        {
            var button=new Button { Text=text, FlatStyle=FlatStyle.Flat, BackColor=primary?Blue:Slate,
                ForeColor=primary?BackColor:Ink, Cursor=Cursors.Hand, UseVisualStyleBackColor=false,
                Bounds=new Rectangle(P(x),P(y),P(width),P(33)) };
            button.FlatAppearance.BorderSize=0;
            button.FlatAppearance.MouseOverBackColor=primary?Color.FromArgb(151,212,255):Color.FromArgb(42,69,96);
            Controls.Add(button);
            return button;
        }

        void ChooseFile(object sender,EventArgs e)
        {
            using (var picker=new OpenFileDialog {
                Title="Choose an app, script or file", Filter="Apps, scripts and files|*.*|Apps and shortcuts|*.exe;*.lnk|Scripts|*.ps1;*.cmd;*.bat;*.py",
                DereferenceLinks=false, CheckFileExists=true, RestoreDirectory=true, Multiselect=false })
                if (picker.ShowDialog(this)==DialogResult.OK) targetBox.Text=picker.FileName;
        }
        void ChooseFolder(object sender,EventArgs e)
        {
            using (var picker=new FolderBrowserDialog { Description="Choose a folder", ShowNewFolderButton=false })
                if (picker.ShowDialog(this)==DialogResult.OK) targetBox.Text=picker.SelectedPath;
        }
        void Submit(object sender,EventArgs e)
        {
            try
            {
                string target=QuickLink.Normalize(targetBox.Text.Trim());
                string name=nameBox.Text.Trim();
                if (name.Length==0) name=QuickLink.SuggestName(target);
                TargetText=target;
                LabelText=name;
                DialogResult=DialogResult.OK;
            }
            catch (Exception error)
            {
                hint.Text=error.Message;
                hint.ForeColor=Color.FromArgb(255,167,146);
                targetBox.Focus();
                targetBox.SelectAll();
            }
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using (var pen=new Pen(Color.FromArgb(52,71,92),scale))
            {
                e.Graphics.DrawRectangle(pen,0,0,ClientSize.Width-1,ClientSize.Height-1);
                e.Graphics.DrawLine(pen,P(22),P(277),P(W-22),P(277));
            }
        }
        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing) { if (body!=null) body.Dispose(); if (title!=null) title.Dispose(); }
        }
    }
}
