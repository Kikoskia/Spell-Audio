using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Threading.Tasks;

sealed partial class CastMonitor
{
    sealed class TextZone
    {
        public readonly LogReader Reader = new LogReader();
        public Bitmap Image;
        public byte[] Mask;
        public bool Busy, Disabled;
        public double Next, Started;

        public void Reset()
        {
            Reader.Clear();
            Mask = null;
            Next = 0;
            Free(ref Image);
        }
    }

    readonly TextZone notice = new TextZone(), battle = new TextZone();
    readonly Impacts impacts = new Impacts();
    readonly Animation animation = new Animation();
    readonly References references;
    readonly StableHint weapon = new StableHint(), region = new StableHint(), coast = new StableHint();
    AutoLayout layout;
    Bitmap logCheck, scene, equipment, map;
    bool locating, primeLog;
    int context = -2;
    double nextLayout, nextScene, nextEquipment, nextMap, nextWater;

    static void Free(ref Bitmap image)
    {
        if (image != null) image.Dispose();
        image = null;
    }

    void ClearScene()
    {
        notice.Reset();
        battle.Reset();
        Free(ref logCheck);
        Free(ref scene);
        Free(ref equipment);
        Free(ref map);
        weapon.Reset();
        region.Reset();
        coast.Reset();
        impacts.Clear();
        animation.Clear();
        primeLog = true;
        nextScene = nextEquipment = nextMap = 0;
    }

    Rectangle ScreenBox(Rectangle local)
    {
        if (local.Width < 3 || local.Height < 3) return Rectangle.Empty;
        local.Offset(target.Client.Location);
        return target.Client.Contains(local) ? local : Rectangle.Empty;
    }

    bool CaptureZone(Rectangle local, ref Bitmap image)
    {
        var box = ScreenBox(local);
        if (box.IsEmpty || !Visible(true)) return false;
        if (!target.Uncovered(box)) { Pause(); return false; }
        if (image == null || image.Size != box.Size)
        {
            Free(ref image);
            image = new Bitmap(box.Width, box.Height, PixelFormat.Format32bppArgb);
        }
        target.Capture(box, image);
        if (!Visible(true)) return false;
        if (!target.Uncovered(box)) { Pause(); return false; }
        return true;
    }

    // A janela inteira só passa pelo detector de posição. Nenhum OCR recebe esse quadro.
    async void Locate(int token)
    {
        locating = true;
        Bitmap full = null;
        try
        {
            if (!CaptureZone(new Rectangle(Point.Empty, target.Client.Size), ref full)) return;
            AutoLayout found = await Task.Run(() => AutoLayout.Detect(full));
            if (stopped || token != generation || !Ready()) return;
            bool same = layout != null && found.Spells == layout.Spells && found.Log == layout.Log &&
                found.LogCheck == layout.LogCheck && found.Battle == layout.Battle &&
                found.Notice == layout.Notice && found.Viewport == layout.Viewport &&
                found.MiniMap == layout.MiniMap && found.Equipment == layout.Equipment;
            if (!same)
            {
                ResetCrops(layout != null && layout.Spells == found.Spells);
                var spells = ScreenBox(found.Spells);
                var log = reader == null ? Rectangle.Empty : ScreenBox(found.Log);
                target.SetAreas(spells, log);
                width = spells.Width;
                height = spells.Height;
                timer.Interval = PollInterval(spells.Size);
            }
            layout = found;
            if (layout.Viewport.IsEmpty) nextLayout = clock.Elapsed.TotalSeconds + 1;
            SyncMusic();
        }
        catch (Exception)
        {
            if (!stopped && (token == generation || layout == null))
                onError("Não consegui localizar a interface do jogo. Tente a seleção manual.");
        }
        finally
        {
            Free(ref full);
            locating = false;
        }
    }

    // Valida a aba tanto ao recortar quanto ao receber a resposta assíncrona.
    bool CaptureLog(bool copy)
    {
        if (layout == null || layout.LogCheck.IsEmpty || !CaptureZone(layout.LogCheck, ref logCheck)) return false;
        if (!layout.IsLogActive(logCheck) || !layout.LogCheck.Contains(layout.Log))
        {
            primeLog = true;
            logMask = null;
            Free(ref logCheck);
            Free(ref logFrame);
            return false;
        }
        if (copy)
        {
            var source = layout.Log;
            source.Offset(-layout.LogCheck.X, -layout.LogCheck.Y);
            using (var g = Graphics.FromImage(logFrame))
                g.DrawImage(logCheck, new Rectangle(Point.Empty, source.Size), source, GraphicsUnit.Pixel);
        }
        return true;
    }

    bool Track(double now)
    {
        if (!locating && now >= nextLayout)
        {
            nextLayout = now + 4;
            Locate(generation);
        }
        if (stopped || paused || layout == null || layout.Viewport.IsEmpty) return false;
        if (now >= nextScene)
        {
            nextScene = now + .065;
            var view = Animation.Crop(layout.Viewport);
            if (!CaptureZone(view, ref scene)) return false;
            foreach (var hit in animation.Scan(scene, now)) Effect(hit.Id, hit.Pan, true);
        }
        if (reader != null)
        {
            if (!CheckText(notice, layout.Notice, now, .17)) return false;
            if (!CheckText(battle, layout.Battle, now, .38)) return false;
        }
        if (references.HasWeapons && !layout.Equipment.IsEmpty && now >= nextEquipment)
        {
            nextEquipment = now + .55;
            if (!CaptureZone(layout.Equipment, ref equipment)) return false;
            events.WeaponId = weapon.Update(references.Match(equipment, true));
        }
        if (!layout.MiniMap.IsEmpty && now >= nextMap)
        {
            nextMap = now + 1;
            if (!CaptureZone(layout.MiniMap, ref map)) return false;
            if (references.HasRegions)
            {
                region.Update(references.Match(map, false));
                SyncMusic();
            }
            int before = coast.Value;
            int water = coast.Update(References.Water(map) ? 82 : 0);
            int clip;
            if (water != 0 && before == 0 && region.Value == 0 && now >= nextWater && catalog.Ambients.TryGetValue(water, out clip))
            {
                nextWater = now + 30;
                Effect(-clip);
            }
        }
        return true;
    }

    void SyncMusic()
    {
        int index = region.Value > 0 ? region.Value - 1 : events.MusicIndex;
        if (context == index) return;
        music.SetContext(index);
        context = index;
    }

    bool CheckText(TextZone zone, Rectangle area, double now, double delay)
    {
        if (area.IsEmpty || zone.Disabled || now < zone.Next) return true;
        if (zone.Busy)
        {
            if (now - zone.Started > OcrTimeout) Disable(zone);
            return true;
        }
        zone.Next = now + delay;
        if (!CaptureZone(area, ref zone.Image)) return false;
        var mask = zone.Reader.Mask(zone.Image);
        if (SameMask(zone.Mask, mask)) return true;
        CopySnapshot(mask, ref zone.Mask);
        zone.Started = now;
        ReadZone(zone, zone.Mask, area.Size, generation);
        return !paused && !stopped;
    }

    void Disable(TextZone zone)
    {
        zone.Disabled = true;
        zone.Reset();
        if (zone == battle) events.Battle(new string[0]);
        Warn(zone == battle ? "Lista de batalha indisponível." : "Avisos indisponíveis.");
    }

    async void ReadZone(TextZone zone, byte[] data, Size size, int token)
    {
        zone.Busy = true;
        try
        {
            List<string> lines;
            try { lines = await Task.Run(() => zone.Reader.Read(data, size.Width, size.Height)); }
            catch (Exception)
            {
                if (!stopped && token == generation) Disable(zone);
                return;
            }
            if (stopped || zone.Disabled || token != generation || !Ready()) return;
            double now = clock.Elapsed.TotalSeconds;
            bool fresh = Timely(now - zone.Started);
            if (zone == battle)
            {
                if (fresh) events.Battle(lines);
                else { events.Battle(new string[0]); zone.Mask = null; }
                return;
            }
            foreach (int id in events.Notices(lines, now, fresh)) Effect(id);
            SyncMusic();
        }
        catch (Exception)
        {
            if (!stopped && token == generation) onError("Não foi possível conferir os avisos ou a lista de batalha.");
        }
        finally { zone.Busy = false; }
    }
}
