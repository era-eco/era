import java.time.LocalDate;
import java.time.LocalDateTime;
import java.util.List;

public class IntegerLoop {
    private static volatile int sink;

    private static int work(int count) {
        int index = 0;
        int total = 0;
        while (index < count) {
            total += index;
            index++;
        }
        return total;
    }

    public static void main(String[] args) {
        int count = 10_000_000;
        for (int round = 0; round < 3; round++) {
            sink = work(count);
        }
        long started = System.nanoTime();
        int total = work(count);
        long elapsedMicros = (System.nanoTime() - started) / 1_000;
        System.out.println(total);
        System.out.println(elapsedMicros);
        LocalDateTime now = LocalDateTime.now();
        System.out.println(now);
        
    }
}

