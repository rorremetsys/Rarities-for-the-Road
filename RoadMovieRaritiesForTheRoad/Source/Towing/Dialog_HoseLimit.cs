using System;
using UnityEngine;
using Verse;

namespace RoadMovie;

internal sealed class Dialog_HoseLimit : Window
{
    private readonly ThingDef liquid;
    private readonly bool drain;
    private readonly int maximum, step;
    private readonly Func<int, bool> order;
    private int quantity;
    private string buffer;

    public override Vector2 InitialSize => new(480f, 306f);

    internal Dialog_HoseLimit(ThingDef liquid, bool drain, int maximum, int step, Func<int, bool> order)
    {
        this.liquid = liquid;
        this.drain = drain;
        this.step = step;
        this.maximum = quantity = maximum;
        this.order = order;
        buffer = quantity.ToString();
        forcePause = absorbInputAroundWindow = doCloseX = true;
    }

    internal static string Amount(ThingDef type, int count) => type == TankerPump.Water?.Bottle
        ? "RM_HoseWater".Translate(count, (count * ITankerWater.LitresPerBottle).ToString("0.#")).ToString()
        : count.ToString();

    internal void Submit(int amount)
    {
        if (amount < 0 || amount > maximum || amount % step != 0) return;
        if (!order(amount)) Messages.Message("RM_HoseLost".Translate(), RimWorld.MessageTypeDefOf.RejectInput, false);
        Close();
    }

    public override void OnAcceptKeyPressed()
    {
        if (Valid) Submit(quantity);
    }

    private bool Valid => int.TryParse(buffer, out int n) && n == quantity && n > 0 && n <= maximum && n % step == 0;

    public override void DoWindowContents(Rect rect)
    {
        Text.Font = GameFont.Medium;
        Widgets.Label(new Rect(0, 0, rect.width - 22, 38), (drain ? "RM_PumpDrain" : "RM_PumpFill").Translate());
        Text.Font = GameFont.Small;
        Widgets.Label(new Rect(0, 43, rect.width, 46), "RM_HoseAmount".Translate(liquid.LabelCap, Amount(liquid, maximum)));
        Widgets.Label(new Rect(0, 94, rect.width - 125, 32), "RM_HoseCutoff".Translate());
        Widgets.TextFieldNumeric(new Rect(rect.width - 120, 89, 120, 34), ref quantity, ref buffer, 1, maximum);
        if (maximum > step)
        {
            int batches = Mathf.Clamp(Mathf.RoundToInt(quantity / (float)step), 1, maximum / step);
            int choice = Mathf.RoundToInt(Widgets.HorizontalSlider(new Rect(0, 131, rect.width, 28),
                batches, 1, maximum / step, true, roundTo: 1));
            if (choice != batches)
            {
                quantity = choice * step;
                buffer = quantity.ToString();
            }
        }
        Widgets.Label(new Rect(0, 165, rect.width, 50), Valid
            ? "RM_HoseWillMove".Translate(Amount(liquid, quantity))
            : "RM_HoseStep".Translate(step, maximum));
        float width = (rect.width - 20) / 3;
        float y = rect.height - 38;
        if (Widgets.ButtonText(new Rect(0, y, width, 38), "Cancel".Translate())) Close();
        if (Widgets.ButtonText(new Rect(width + 10, y, width, 38), "RM_PumpUnlimited".Translate())) Submit(0);
        if (Widgets.ButtonText(new Rect(width * 2 + 20, y, width, 38), "RM_HoseOrder".Translate(), active: Valid) && Valid)
            Submit(quantity);
    }
}
