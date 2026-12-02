#include "calibration/mic_metrics.h"
#include <iostream>
#include <limits>
#include <stdexcept>
using namespace wavesync::calibration;
void check(bool b,const char* why){if(!b)throw std::runtime_error(why);}
int main(){try{
    MicMetrics m;check(m.rms()==0,"empty");
    m.add(.5f);m.add(-.5f);check(m.rms()==.5&&m.peak==.5,"level and polarity");
    m.silence(1,2);check(m.frames==1&&m.samples==4&&std::abs(m.rms()-std::sqrt(.125))<1e-10,"silent frames");
    m.add(1);check(m.clipped==1&&m.peak==1,"clip");
    m.add(std::numeric_limits<float>::quiet_NaN());check(m.invalid==1&&std::isfinite(m.rms()),"invalid sample");
    std::cout<<"Microphone metrics checks passed\n";
}catch(const std::exception& e){std::cerr<<e.what()<<"\n";return 1;}}
