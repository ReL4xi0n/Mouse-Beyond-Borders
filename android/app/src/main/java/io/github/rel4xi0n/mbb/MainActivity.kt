package io.github.rel4xi0n.mbb

import android.app.Activity
import android.os.Bundle
import android.widget.EditText
import android.widget.LinearLayout
import android.widget.TextView

/**
 * Placeholder screen; the setup wizard and status view come in a later plan.
 * The text field is a scratch area for trying the PC keyboard (the probe types into it and reads it back).
 */
class MainActivity : Activity() {
    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        val field = EditText(this).apply {
            hint = "Buraya PC klavyesiyle yazmayı deneyin"
            contentDescription = "mbb-scratch"
        }
        setContentView(LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(48, 96, 48, 48)
            addView(TextView(context).apply {
                text = "Mouse Beyond Borders"
                textSize = 22f
            })
            addView(field)
        })
        field.requestFocus()
    }
}
