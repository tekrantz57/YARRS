using Yarrs.Core;
using Yarrs.Storage;

namespace Yarrs.Win;

internal sealed partial class MainForm
{
    private void EditRacer(Racer? racer, CredentialKey? firstCard = null)
    {
        using var dialog = new Form
        {
            Text = racer == null ? "New racer" : "Edit racer", Font = Font,
            FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent,
            ShowInTaskbar = false, MinimizeBox = false, MaximizeBox = false,
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, BackColor = Color.White
        };
        TextBox Field(string label, string? value) => new() { Width = 440, AccessibleName = label, Text = value ?? "" };
        var name = Field("Full name", racer?.Name);
        var nickname = Field("Nickname (optional)", racer?.Nickname);
        var contact = Field("Contact (optional)", racer?.Contact);
        var owner = DropDown("Assign to");
        owner.Width = 440;
        var cards = new ListBox { Width = 440, Height = 84, AccessibleName = "RFID cards", IntegralHeight = false };
        var manual = Field("Manual UID", null);
        manual.Width = 270;
        manual.PlaceholderText = "Or enter a UID manually";
        var feedback = Status("Scan a card or fob. You can also save without a card.");
        feedback.MaximumSize = new Size(440, 0);
        var reader = LabelFor(_readerStatus.Text);
        reader.MaximumSize = new Size(440, 0);
        reader.ForeColor = Navy;
        void UpdateReader(object? sender, EventArgs e) => reader.Text = _readerStatus.Text;
        void Report(string text, bool error = false)
        {
            feedback.ForeColor = error ? Color.Firebrick : Navy;
            feedback.Text = text;
        }

        var additions = new List<CredentialKey>();
        var revocations = new HashSet<Guid>();
        List<Credential> active = [];
        var change = ButtonFor("Remove", ChangeCard);
        void UpdateAction()
        {
            int i = cards.SelectedIndex;
            change.Enabled = i >= 0;
            change.Text = i < 0 || i >= active.Count ? "Remove" :
                revocations.Contains(active[i].Id) ? "Undo revoke" : "Revoke";
        }
        void RefreshCards(int selected = 0)
        {
            cards.Items.Clear();
            foreach (var card in active)
                cards.Items.Add($"{card.Key.Identifier}   {(revocations.Contains(card.Id) ? "Revoke on save" : "Active")}");
            foreach (var key in additions) cards.Items.Add($"{key.Identifier}   Add on save");
            cards.SelectedIndex = Math.Min(selected, cards.Items.Count - 1);
        }
        void ChangeCard()
        {
            int i = cards.SelectedIndex;
            if (i < 0) return;
            if (i >= active.Count) additions.RemoveAt(i - active.Count);
            else if (!revocations.Remove(active[i].Id)) revocations.Add(active[i].Id);
            RefreshCards(i);
            Report("Review the list above. Changes take effect when you save.");
        }
        cards.SelectedIndexChanged += (_, _) => UpdateAction();
        UpdateAction();
        void LoadCards()
        {
            active = racer == null ? [] : _store.Credentials(racer.Id)
                .Where(c => c.Key.IsRfid && c.RevokedUtc == null).ToList();
            RefreshCards();
        }
        void Capture(CredentialKey key)
        {
            if (!key.IsRfid) { Report("Only RFID cards can be added here.", true); return; }
            if (_store.FindRacer(key) is Racer assigned)
            {
                Report($"{key.Identifier} already belongs to {DisplayRacer(assigned)}.", true);
                return;
            }
            if (additions.Contains(key)) { Report($"{key.Identifier} is already in the list."); return; }
            additions.Add(key);
            RefreshCards(active.Count + additions.Count - 1);
            Report($"{key.Identifier} captured. Scan another card or save.");
        }
        void AddManual()
        {
            try { Capture(CredentialKey.Rfid(manual.Text)); manual.Clear(); }
            catch (ArgumentException ex) { Report(ex.Message, true); }
        }
        var add = ButtonFor("Add UID", AddManual);
        manual.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Enter) return;
            e.SuppressKeyPress = true;
            add.PerformClick();
        };
        Racer? saved = null;
        var save = Primary(ButtonFor("Save", () =>
        {
            if (!string.IsNullOrWhiteSpace(manual.Text)) { Report("Click Add UID or clear the manual field first.", true); return; }
            try
            {
                saved = _store.SaveRacer(racer?.Id, name.Text, nickname.Text, contact.Text, additions, revocations);
                dialog.DialogResult = DialogResult.OK;
            }
            catch (Exception ex) { Report(ex.Message, true); }
        }));
        bool register = false;
        var proceed = ButtonFor("Save and register", () =>
        {
            register = true;
            save.PerformClick();
            if (saved == null) register = false;
        });
        var cancel = ButtonFor("Cancel", () => dialog.DialogResult = DialogResult.Cancel);
        dialog.AcceptButton = save;
        dialog.CancelButton = cancel;
        var rows = new List<Control>();
        LoadCards();
        if (firstCard != null)
        {
            owner.Items.Add("New racer");
            foreach (var existing in _allRacers) owner.Items.Add(DisplayRacer(existing));
            owner.SelectedIndex = 0;
            rows.AddRange([LabelFor("Assign to"), owner]);
            string[] draft = ["", "", ""];
            owner.SelectedIndexChanged += (_, _) =>
            {
                if (racer == null) draft = [name.Text, nickname.Text, contact.Text];
                racer = owner.SelectedIndex > 0 ? _allRacers[owner.SelectedIndex - 1] : null;
                dialog.Text = racer == null ? "New racer" : "Assign cards to existing racer";
                name.Text = racer?.Name ?? draft[0];
                nickname.Text = racer?.Nickname ?? draft[1];
                contact.Text = racer?.Contact ?? draft[2];
                name.ReadOnly = nickname.ReadOnly = contact.ReadOnly = racer != null;
                revocations.Clear();
                LoadCards();
            };
            Capture(firstCard);
        }
        rows.AddRange([LabelFor(name.AccessibleName!), name, LabelFor(nickname.AccessibleName!), nickname,
            LabelFor(contact.AccessibleName!), contact, Flow(LabelFor("RFID cards (optional)"), change),
            cards, reader, feedback, Flow(manual, add), Flow(save, proceed, cancel)]);
        var fields = Vertical(rows.ToArray());
        fields.Dock = DockStyle.None;
        fields.Padding = new Padding(14);
        dialog.MaximumSize = Screen.FromControl(this).WorkingArea.Size;
        dialog.AutoScroll = true;
        dialog.Controls.Add(fields);
        _captureCard = Capture;
        _readerStatus.TextChanged += UpdateReader;
        try { InModal(() => dialog.ShowDialog(this)); }
        finally
        {
            _readerStatus.TextChanged -= UpdateReader;
            _captureCard = null;
            ClearPending();
        }
        if (saved == null) { _scan.Text = "Cancelled. No changes saved."; return; }
        _lookup = additions.LastOrDefault();
        _search.Clear();
        RefreshRacers(saved.Id);
        RefreshRoster();
        _scan.Text = $"Saved {saved}. No race entry added.";
        if (register)
        {
            if (_events.SelectedItem == null || _choices.Items.Count==0)
            {
                _tabs.SelectedTab=_setup;
                _scan.Text="Racer saved. Choose an event and class before registering.";
            }
            else DirectorVisit(saved);
        }
    }
}
