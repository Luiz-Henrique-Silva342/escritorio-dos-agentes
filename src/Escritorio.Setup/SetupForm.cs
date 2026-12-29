using System;
using System.Diagnostics;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Escritorio.Setup
{
    internal sealed class SetupForm : Form
    {
        private readonly Installer _installer;
        private readonly InstallTarget _target;
        private readonly Label _title = new() { AutoSize = true, Font = new Font("Segoe UI Semibold", 16) };
        private readonly Label _text = new() { AutoSize = true, MaximumSize = new Size(420, 0), Margin = new Padding(3, 8, 3, 12) };
        private readonly CheckBox _desktop = new() { AutoSize = true, Text = "Atalho na área de trabalho" };
        private readonly CheckBox _autostart = new() { AutoSize = true, Text = "Iniciar com o Windows" };
        private readonly ProgressBar _progress = new() { Width = 420, Style = ProgressBarStyle.Marquee, Visible = false };
        private readonly Button _action = new() { AutoSize = true, MinimumSize = new Size(110, 32) };
        private readonly Button _close = new() { AutoSize = true, MinimumSize = new Size(110, 32), Text = "Cancelar" };
        private bool _isWorking;

        public SetupForm(Installer installer, InstallTarget target)
        {
            _installer = installer;
            _target = target;

            Text = "Instalador do " + InstallTarget.AppName;
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            Font = new Font("Segoe UI", 10);
            AutoScaleMode = AutoScaleMode.Dpi;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Padding = new Padding(20);

            var isUpdate = installer.IsInstalled;
            _title.Text = (isUpdate ? "Atualizar o " : "Instalar o ") + InstallTarget.AppName;
            _text.Text = $"Só para o seu usuário, em {target.ProgramFolder}.\n\nSe o escritório estiver aberto, ele será fechado.";
            _desktop.Checked = !isUpdate || installer.HasDesktopShortcut;
            _autostart.Checked = !isUpdate || installer.StartsWithWindows;
            _action.Text = isUpdate ? "Atualizar" : "Instalar";
            _action.Click += OnInstallClicked;
            _close.Click += (_, _) => Close();
            AcceptButton = _action;
            CancelButton = _close;

            var buttons = new FlowLayoutPanel
            {
                AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill, Margin = new Padding(0, 16, 0, 0),
            };
            buttons.Controls.AddRange([_action, _close]);
            var layout = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Dock = DockStyle.Fill };
            layout.Controls.AddRange([_title, _text, _desktop, _autostart, _progress, buttons]);
            Controls.Add(layout);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            // Fechar no meio deixaria a instalação pela metade.
            e.Cancel = _isWorking;
            base.OnFormClosing(e);
        }

        private async void OnInstallClicked(object sender, EventArgs e)
        {
            var (desktop, autostart) = (_desktop.Checked, _autostart.Checked);
            SetWorking(true);
            try
            {
                await Task.Run(() =>
                {
                    using var payload = Program.OpenPayload();
                    _installer.Install(payload, desktop, autostart);
                });
                SetWorking(false);
                ShowFinished();
            }
            catch (Exception ex)
            {
                SetWorking(false);
                MessageBox.Show(
                    this, $"Não foi possível instalar.\n\n{ex.Message}", Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void SetWorking(bool isWorking)
        {
            _isWorking = isWorking;
            _progress.Visible = isWorking;
            _action.Enabled = _close.Enabled = _desktop.Enabled = _autostart.Enabled = !isWorking;
        }

        private void ShowFinished()
        {
            _title.Text = "Tudo pronto";
            _text.Text = "O escritório já está aberto na sua tela.\n\nArraste para mudar de lugar, use a roda do mouse para mudar o "
                + "tamanho e a engrenagem para escolher quais agentes aparecem.";
            _desktop.Visible = _autostart.Visible = _action.Visible = false;
            _close.Text = "Concluir";
            Process.Start(new ProcessStartInfo(_target.AppProgram) { UseShellExecute = true })?.Dispose();
        }
    }
}
