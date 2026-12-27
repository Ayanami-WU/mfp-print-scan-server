using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Drawing2D;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

sealed class SettingsWindow : Form {
    static readonly Color Ink = Color.FromArgb(27,46,73), Secondary = Color.FromArgb(83,102,125);
    static readonly Color Accent = Color.FromArgb(31,91,190);
    readonly ComboBox mode = new ComboBox();
    readonly Label status = new Label();
    readonly TextBox printer = new TextBox(), scanner = new TextBox();
    readonly PictureBox printPicture = new PictureBox(), scanPicture = new PictureBox();
    readonly Profile profile;
    Button apply;
    bool working;
    public SettingsWindow() {
        Text = "MFP LAN  ·  设备设置";
        Font = new Font("Microsoft YaHei UI", 9.5f);
        BackColor = Color.FromArgb(242,246,252);
        ForeColor = Ink;
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleDimensions = new SizeF(96,96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(636, 590);
        profile = Controller.Current();
        LabelAt(this, "局域网设备", 24,18, 360,38, 17,true);
        LabelAt(this, "分别设置其他设备看到的名称和图标。名称留空时使用系统名称。", 26,60,590,29,9.6f,false);
        Card(true, 97);
        Card(false, 286);
        LabelAt(this, "更改后会短暂重启桥接服务。请先确认没有人在打印或扫描。", 26,455,589,26,9.5f,false);
        status.SetBounds(26,493,579,30);
        status.ForeColor = Secondary;
        status.Text = "本机队列  ·  " + Controller.info.queue;
        status.AutoEllipsis = true;
        Controls.Add(status);
        ButtonAt(this,"恢复推荐设置",24,533,136, (o,e) => {
            Profile d = Controller.Defaults();
            printer.Text=d.printer_name;
            scanner.Text=d.scanner_name;
            mode.SelectedIndex=d.color=="monochrome" ? 1 : 0;
            profile.printer_png=profile.scanner_png="";
            LoadIcon(true); LoadIcon(false);
            status.Text="已恢复预览，点击“保存并应用”后生效。";
        });
        ButtonAt(this,"关闭",360,533,94, (o,e)=>Close());
        apply=ButtonAt(this,"保存并应用",466,533,144,(o,e)=>Save(), true);
        FormClosing += (o,e)=>{if (working) e.Cancel = true;};
        FormClosed += (o,e)=>{printPicture.Image?.Dispose(); scanPicture.Image?.Dispose();};
    }
    static Label LabelAt(Control parent, string text, int x,int y,int w,int h,float size,bool bold) {
        var label = new Label { Text=text, AutoEllipsis=true, ForeColor=bold ? Ink : Secondary,
            Font=new Font("Microsoft YaHei UI",size,bold ? FontStyle.Bold : FontStyle.Regular),
            TextAlign=ContentAlignment.MiddleLeft };
        label.SetBounds(x,y,w,h); parent.Controls.Add(label); return label;
    }
    static Button ButtonAt(Control parent,string title,int x,int y,int w,EventHandler click,bool primary=false) {
        var b = new Button {Text=title, BackColor=primary?Accent:Color.White, ForeColor=primary?Color.White:Ink,
            FlatStyle=FlatStyle.Flat, Cursor=Cursors.Hand, UseVisualStyleBackColor=false };
        b.FlatAppearance.BorderColor=primary ? Accent : Color.FromArgb(206,218,235);
        b.FlatAppearance.MouseOverBackColor=primary ? Color.FromArgb(27,78,164) : Color.FromArgb(233,241,253);
        b.SetBounds(x,y,w,36); b.Click+=click; parent.Controls.Add(b); return b;
    }
    void Card(bool printing, int y) {
        Panel card = new Panel {BackColor=Color.White};
        card.SetBounds(24,y,588,printing?175:154);
        Controls.Add(card);
        var icon = printing ? printPicture : scanPicture;
        icon.SizeMode=PictureBoxSizeMode.Zoom;
        icon.SetBounds(17,17,118,118);
        card.Controls.Add(icon);
        LoadIcon(printing);
        LabelAt(card,printing ? "打印机   /   AirPrint · IPP" : "扫描仪   /   AirScan",154,12,385,29,11,true);
        var field = printing ? printer : scanner;
        field.Text = (printing ? profile.printer_name : profile.scanner_name) ?? "";
        field.MaxLength=63;
        field.SetBounds(157,48,408,30);
        field.AccessibleName=printing?"打印机名称":"扫描仪名称";
        card.Controls.Add(field);
        ButtonAt(card,"选择图片…",157,86,120,(o,e)=>Choose(printing));
        ButtonAt(card,"使用内置图标",286,86,132,(o,e)=>{
            if (printing) profile.printer_png=""; else profile.scanner_png="";
            LoadIcon(printing);
        });
        if (printing) {
            LabelAt(card,"打印颜色",154,130,85,30,9.4f,false);
            mode.AccessibleName="打印颜色";
            mode.SetBounds(242,132,323,28);
            mode.DropDownStyle=ComboBoxStyle.DropDownList;
            mode.Items.AddRange(new object[]{"自动识别驱动能力","仅黑白","彩色与黑白（仅彩色机型）"});
            mode.SelectedIndex=(!String.Equals(Controller.info.queue,profile.queue,StringComparison.OrdinalIgnoreCase)) ? 0 :
                profile.color=="monochrome" ? 1 : profile.color=="color" ? 2 : 0;
            card.Controls.Add(mode);
        }
    }
    void LoadIcon(bool printing) {
        var box = printing ? printPicture : scanPicture;
        string custom=printing?profile.printer_png:profile.scanner_png;
        byte[] bytes;
        try {
            bytes=String.IsNullOrEmpty(custom) ? File.ReadAllBytes(Controller.Artwork(printing?"printer":"scanner")) :
                Convert.FromBase64String(custom);
            using (var stream = new MemoryStream(bytes))
            using (var image = Image.FromStream(stream, false, true)) {
                var copy=new Bitmap(image);
                box.Image?.Dispose(); box.Image=copy;
            }
        } catch (Exception) when (!String.IsNullOrEmpty(custom)) {
            if (printing) profile.printer_png=""; else profile.scanner_png="";
            LoadIcon(printing);
        }
    }
    void Choose(bool printing) {
        using (var file = new OpenFileDialog { Title = "选择用于局域网广播的图片",
                Filter = "图片文件 (*.png, *.jpg, *.jpeg, *.bmp)|*.png;*.jpg;*.jpeg;*.bmp", Multiselect=false }) {
            if (file.ShowDialog(this)!=DialogResult.OK) return;
            try {
                if (new FileInfo(file.FileName).Length > 12*1024*1024)
                    throw new InvalidDataException("图片过大，请选择小于 12 MB 的文件。");
                using (var src=Image.FromFile(file.FileName)) {
                    if (src.Width>8192 || src.Height>8192 || ((long)src.Width*src.Height)>25000000)
                        throw new InvalidDataException("图片分辨率太高，请选择不超过 2500 万像素的图片。");
                    if (Array.IndexOf(src.PropertyIdList,274)>=0) {
                        var orientations=new[]{0,0,4,2,6,5,1,7,3};
                        int o=src.GetPropertyItem(274).Value[0];
                        if (o<orientations.Length) src.RotateFlip((RotateFlipType)orientations[o]);
                    }
                    using (var output = new Bitmap(512,512,PixelFormat.Format32bppArgb))
                    using (var memory = new MemoryStream()) {
                        using (var g = Graphics.FromImage(output)) {
                            g.Clear(Color.Transparent);
                            g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                            g.PixelOffsetMode=PixelOffsetMode.HighQuality;
                            float s=512f/Math.Max(src.Width,src.Height);
                            float w=src.Width*s,h=src.Height*s;
                            g.DrawImage(src,(512-w)/2,(512-h)/2,w,h);
                        }
                        output.Save(memory,ImageFormat.Png);
                        var value=Convert.ToBase64String(memory.ToArray());
                        if (printing) profile.printer_png=value; else profile.scanner_png=value;
                    }
                }
                LoadIcon(printing);
            } catch (Exception ex) {
                MessageBox.Show(this,"无法使用这张图片。\n"+ex.Message,Text,MessageBoxButtons.OK,MessageBoxIcon.Warning);
            }
        }
    }
    static string ValidName(TextBox field) {
        var s = field.Text.Trim().Normalize();
        if (Encoding.UTF8.GetByteCount(s)>63 || s.IndexOfAny(new[]{'.','\\','/'})!=-1 ||
            Array.Exists(s.ToCharArray(),Char.IsControl)) {
            field.Focus();
            throw new ArgumentException("名称最多 63 个 UTF-8 字节（约 21 个汉字），请勿使用英文句点、斜杠或控制字符。");
        }
        return s;
    }
    async void Save() {
        try {
            profile.printer_name=ValidName(printer);
            profile.scanner_name=ValidName(scanner);
            profile.queue=Controller.info.queue;
            profile.color=new[]{"auto","monochrome","color"}[mode.SelectedIndex];
            working=true;
            UseWaitCursor=true;
            Enabled=false;
            status.Text="正在应用设置并重启服务，请稍候…";
            Refresh();
            await Task.Run(() => Controller.Apply(profile));
            status.ForeColor=Color.FromArgb(10,110,87);
            status.Text="已应用。若设备仍显示旧名称或图标，请重新搜索并添加。";
        } catch (Exception ex) {
            status.ForeColor=Color.FromArgb(162,54,54);
            status.Text="未能应用，请查看提示。";
            MessageBox.Show(this,ex.Message,Text,MessageBoxButtons.OK,MessageBoxIcon.Warning);
        } finally { working=false; UseWaitCursor=false; Enabled=true; }
    }
}
