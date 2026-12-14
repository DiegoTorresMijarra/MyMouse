package dev.mymouse

import android.content.Context
import android.view.View
import android.view.ViewGroup

/**
 * Rejilla que se adapta al ancho disponible (v7.3): cada celda mide como mucho [minCellDp] de ancho mínimo y hay tantas columnas
 * como quepan (entre [minColumns] y [maxColumns]): 2 en un móvil en vertical, más en horizontal o en una tableta. Todas las celdas
 * de una fila tienen el mismo ancho y la misma altura (la de la más alta), así que los botones salen iguales y nada se corta ni
 * desborda al girar el móvil. Las celdas se añaden con `addView`; se ignoran los márgenes de sus parámetros y se usa [gapDp].
 */
class AdaptiveGrid(
    context: Context,
    private val minCellDp: Float = 150f,
    private val minColumns: Int = 2,
    private val maxColumns: Int = 5,
    private val gapDp: Float = 8f,
) : ViewGroup(context) {
    private val d = resources.displayMetrics.density
    private val gap get() = (gapDp * d).toInt()

    private fun visibleChildren() = (0 until childCount).map { getChildAt(it) }.filter { it.visibility != View.GONE }

    /** Cuántas columnas caben en [availableWidth] píxeles. */
    internal fun columnsFor(availableWidth: Int): Int {
        val cell = (minCellDp * d).toInt().coerceAtLeast(1)
        return ((availableWidth + gap) / (cell + gap)).coerceIn(minColumns, maxColumns)
    }

    // Filas de la última medida: la altura de cada una.
    private var rowHeights = IntArray(0)
    private var columns = minColumns

    override fun onMeasure(widthMeasureSpec: Int, heightMeasureSpec: Int) {
        val width = MeasureSpec.getSize(widthMeasureSpec) - paddingLeft - paddingRight
        val kids = visibleChildren()
        columns = columnsFor(width).coerceAtMost(kids.size.coerceAtLeast(1))
        val cellWidth = ((width - gap * (columns - 1)) / columns).coerceAtLeast(0)
        val rows = (kids.size + columns - 1) / columns
        rowHeights = IntArray(rows)
        kids.forEachIndexed { i, child ->
            child.measure(
                MeasureSpec.makeMeasureSpec(cellWidth, MeasureSpec.EXACTLY),
                MeasureSpec.makeMeasureSpec(0, MeasureSpec.UNSPECIFIED),
            )
            rowHeights[i / columns] = maxOf(rowHeights[i / columns], child.measuredHeight)
        }
        // Segunda pasada: todas las celdas de la fila con la altura de la más alta.
        kids.forEachIndexed { i, child ->
            child.measure(
                MeasureSpec.makeMeasureSpec(cellWidth, MeasureSpec.EXACTLY),
                MeasureSpec.makeMeasureSpec(rowHeights[i / columns], MeasureSpec.EXACTLY),
            )
        }
        val height = rowHeights.sum() + gap * (rows - 1).coerceAtLeast(0) + paddingTop + paddingBottom
        setMeasuredDimension(MeasureSpec.getSize(widthMeasureSpec), resolveSize(height, heightMeasureSpec))
    }

    override fun onLayout(changed: Boolean, l: Int, t: Int, r: Int, b: Int) {
        val kids = visibleChildren()
        val width = r - l - paddingLeft - paddingRight
        val cellWidth = ((width - gap * (columns - 1)) / columns).coerceAtLeast(0)
        var y = paddingTop
        for (row in rowHeights.indices) {
            for (col in 0 until columns) {
                val child = kids.getOrNull(row * columns + col) ?: break
                val x = paddingLeft + col * (cellWidth + gap)
                child.layout(x, y, x + cellWidth, y + rowHeights[row])
            }
            y += rowHeights[row] + gap
        }
    }

    override fun checkLayoutParams(p: LayoutParams?): Boolean = p != null
    override fun generateDefaultLayoutParams(): LayoutParams = LayoutParams(LayoutParams.MATCH_PARENT, LayoutParams.WRAP_CONTENT)
    override fun generateLayoutParams(p: LayoutParams?): LayoutParams = p ?: generateDefaultLayoutParams()
}
