import com.comsol.model.Model;
import com.comsol.model.util.ModelUtil;
import java.io.PrintStream;
import java.nio.charset.StandardCharsets;

/** Read parameter definitions on an isolated copy, never run a study or save. */
public final class WorkflowParameters {
    public static void main(String[] args) {
        int code = 0;
        try { read(args); }
        catch (Throwable failure) {
            failure.printStackTrace(System.err);
            code = 1;
        }
        // COMSOL leaves non-daemon threads running after clear(). Let the JVM
        // execute its shutdown hooks before the preview controller times out.
        System.exit(code);
    }

    private static void read(String[] args) throws Exception {
        if (args.length != 1) throw new IllegalArgumentException("model");
        PrintStream out = new PrintStream(System.out, true, StandardCharsets.UTF_8);
        ExportDriver.initReader();
        try {
            Model m = ModelUtil.loadCopy("hub_parameters", args[0]);
            out.println("名称\t表达式\t单位\t说明");
            for (String key : m.param().varnames()) {
                String unit;
                try { unit = m.param().evaluateUnit(key); }
                catch (RuntimeException ex) { unit = "无法求值"; }
                out.printf("%s\t%s\t%s\t%s%n", key, m.param().get(key),
                        unit == null ? "" : unit, m.param().descr(key));
            }
        } finally { ModelUtil.clear(); }
    }
}
