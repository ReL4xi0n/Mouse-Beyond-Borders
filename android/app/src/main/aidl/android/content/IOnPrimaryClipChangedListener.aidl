package android.content;

// Hidden framework interface; declared here only so a Stub can be compiled. At run time the
// framework's own class (same descriptor) is loaded first.
oneway interface IOnPrimaryClipChangedListener {
    void dispatchPrimaryClipChanged();
}
