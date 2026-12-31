package io.github.jeiel85.homebase.push

import android.graphics.Bitmap
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Paint
import android.graphics.Path
import android.graphics.Typeface
import io.github.jeiel85.homebase.data.PcMark

/** The app's house badge ([io.github.jeiel85.homebase.ui.PcBadge]) as a bitmap, for what Android draws itself. */
internal object HouseBadge {
    /** For a notification: the house in the PC's colour, its letter in white. */
    fun draw(mark: PcMark, size: Int): Bitmap = bitmap(size) { canvas ->
        house(canvas, size * 0.03f, 0f, size * 0.94f, size.toFloat(), mark.argb)
        letter(canvas, mark.letter, size / 2f, size * 0.6f, size * 0.46f, Color.WHITE)
    }

    /**
     * For a share sheet shortcut, an adaptive icon: the colour fills the whole square, and a white house with the
     * letter stands in the middle, inside the part every launcher mask keeps.
     */
    fun adaptive(argb: Int, letter: String, size: Int): Bitmap = bitmap(size) { canvas ->
        canvas.drawColor(argb)
        val w = size * 0.42f
        val top = size * 0.28f
        house(canvas, (size - w) / 2, top, w, w * 1.04f, Color.WHITE)
        letter(canvas, letter, size / 2f, top + w * 0.625f, w * 0.48f, argb)
    }

    private inline fun bitmap(size: Int, draw: (Canvas) -> Unit): Bitmap =
        Bitmap.createBitmap(size, size, Bitmap.Config.ARGB_8888).also { draw(Canvas(it)) }

    private fun house(canvas: Canvas, x: Float, y: Float, w: Float, h: Float, argb: Int) {
        val r = w * 0.13f
        val eaves = y + h * 0.36f
        val path = Path().apply {
            moveTo(x + w * 0.44f, y + h * 0.045f)
            quadTo(x + w * 0.5f, y, x + w * 0.56f, y + h * 0.045f)
            lineTo(x + w - r * 0.4f, eaves - r * 0.35f)
            quadTo(x + w, eaves, x + w, eaves + r * 0.6f)
            lineTo(x + w, y + h - r)
            quadTo(x + w, y + h, x + w - r, y + h)
            lineTo(x + r, y + h)
            quadTo(x, y + h, x, y + h - r)
            lineTo(x, eaves + r * 0.6f)
            quadTo(x, eaves, x + r * 0.4f, eaves - r * 0.35f)
            close()
        }
        canvas.drawPath(path, Paint(Paint.ANTI_ALIAS_FLAG).apply { color = argb })
    }

    private fun letter(canvas: Canvas, text: String, cx: Float, cy: Float, textSize: Float, argb: Int) {
        val paint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
            color = argb
            textAlign = Paint.Align.CENTER
            typeface = Typeface.DEFAULT_BOLD
            this.textSize = textSize
        }
        canvas.drawText(text, cx, cy - (paint.descent() + paint.ascent()) / 2, paint)
    }
}
