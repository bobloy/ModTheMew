// Headless Ghidra 12.2 verification & prologue inspection postScript for ModTheMew.
// Invoked by `python tools/ghidra_relocate.py --ghidra` into gitignored `game/ghidra_projects/`.
//@category ModTheMew

import ghidra.app.cmd.disassemble.DisassembleCommand;
import ghidra.app.cmd.function.CreateFunctionCmd;
import ghidra.app.script.GhidraScript;
import ghidra.program.model.address.Address;
import ghidra.program.model.address.AddressSet;
import ghidra.program.model.listing.Function;
import ghidra.program.model.listing.Instruction;
import ghidra.program.model.listing.Listing;
import ghidra.program.model.symbol.Symbol;

import java.io.BufferedReader;
import java.io.BufferedWriter;
import java.io.FileReader;
import java.io.FileWriter;
import java.util.ArrayList;
import java.util.List;

public class ModTheMewRelocate extends GhidraScript {

    private static String jsonEscape(String s) {
        if (s == null) return "";
        return s.replace("\\", "\\\\")
                .replace("\"", "\\\"")
                .replace("\n", "\\n")
                .replace("\r", "\\r");
    }

    @Override
    protected void run() throws Exception {
        String[] args = getScriptArgs();
        if (args.length < 2) {
            printerr("Usage: ModTheMewRelocate.java <targets_in.txt> <out.json>");
            return;
        }

        String inPath = args[0];
        String outPath = args[1];

        List<String> specs = new ArrayList<>();
        try (BufferedReader br = new BufferedReader(new FileReader(inPath))) {
            String line;
            while ((line = br.readLine()) != null) {
                line = line.trim();
                if (!line.isEmpty() && line.indexOf(':') > 0) {
                    specs.add(line);
                }
            }
        }

        Address imageBase = currentProgram.getImageBase();
        Listing listing = currentProgram.getListing();

        StringBuilder sb = new StringBuilder();
        sb.append("{\n");
        sb.append("  \"program\": \"").append(jsonEscape(currentProgram.getName())).append("\",\n");
        sb.append("  \"image_base\": \"0x").append(Long.toHexString(imageBase.getOffset()).toUpperCase()).append("\",\n");
        sb.append("  \"targets\": {\n");

        for (int i = 0; i < specs.size(); i++) {
            String spec = specs.get(i);
            int colon = spec.indexOf(':');
            String key = spec.substring(0, colon);
            String rvaStr = spec.substring(colon + 1).trim();
            long rva = rvaStr.startsWith("0x") || rvaStr.startsWith("0X")
                    ? Long.parseLong(rvaStr.substring(2), 16)
                    : Long.parseLong(rvaStr);

            Address addr = imageBase.add(rva);
            if (listing.getInstructionAt(addr) == null) {
                AddressSet set = new AddressSet(addr, addr.add(64));
                DisassembleCommand disCmd = new DisassembleCommand(addr, set, true);
                disCmd.applyTo(currentProgram, monitor);
            }
            Function fn = listing.getFunctionAt(addr);
            if (fn == null && listing.getInstructionAt(addr) != null) {
                CreateFunctionCmd fnCmd = new CreateFunctionCmd(addr);
                fnCmd.applyTo(currentProgram, monitor);
                fn = listing.getFunctionAt(addr);
            }

            Symbol sym = currentProgram.getSymbolTable().getPrimarySymbol(addr);
            String symName = sym != null ? sym.getName(true) : (fn != null ? fn.getName(true) : "");

            boolean ripSafe14 = true;
            int covered = 0;
            StringBuilder insSummary = new StringBuilder();
            Instruction ins = listing.getInstructionAt(addr);
            int steps = 0;
            while (ins != null && covered < 14 && steps < 10) {
                String repr = ins.toString();
                if (steps > 0) insSummary.append("; ");
                insSummary.append(repr);
                if (repr.contains("RIP") || repr.contains("rip") || ins.getFlowType().isCall() || ins.getFlowType().isJump()) {
                    ripSafe14 = false;
                }
                covered += ins.getLength();
                ins = ins.getNext();
                steps++;
            }

            sb.append("    \"").append(jsonEscape(key)).append("\": {\n");
            sb.append("      \"rva\": \"0x").append(Long.toHexString(rva).toUpperCase()).append("\",\n");
            sb.append("      \"va\": \"0x").append(Long.toHexString(addr.getOffset()).toUpperCase()).append("\",\n");
            sb.append("      \"symbol\": \"").append(jsonEscape(symName)).append("\",\n");
            sb.append("      \"has_instruction\": ").append(listing.getInstructionAt(addr) != null).append(",\n");
            sb.append("      \"stolen_14b_bytes\": ").append(covered).append(",\n");
            sb.append("      \"rip_safe_14b\": ").append(ripSafe14).append(",\n");
            sb.append("      \"prologue_ir\": \"").append(jsonEscape(insSummary.toString())).append("\"\n");
            sb.append("    }").append(i + 1 < specs.size() ? "," : "").append("\n");
        }

        sb.append("  }\n}\n");
        try (BufferedWriter bw = new BufferedWriter(new FileWriter(outPath))) {
            bw.write(sb.toString());
        }
        println("ModTheMewRelocate wrote " + outPath + " (" + specs.size() + " targets)");
    }
}
