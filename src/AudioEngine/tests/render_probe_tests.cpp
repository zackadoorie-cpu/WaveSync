#include "calibration/render_probe.h"
#include <iostream>
#include <stdexcept>
using namespace wavesync::calibration;
void check(bool b,const char* msg){if(!b)throw std::runtime_error(msg);}
int main(){try{
    for(unsigned rate:{8000u,44100u,48000u,96000u,384000u}){
        double energy=0;float peak=0;
        for(uint64_t i=0;i<rate;++i){
            float v=render_probe_sample(i,rate);
            check(std::isfinite(v)&&std::abs(v)<=test_amplitude,"bounded amplitude");
            if(i<rate/4||i>=rate/4+rate/10)check(v==0,"silent outside chirp");
            peak=std::max(peak,std::abs(v));energy+=v*v;
        }
        check(energy>0&&peak>.015f,"nonzero probe");
        check(render_probe_sample(rate/4,rate)==0,"taper begins silent");
        check(std::abs(render_probe_sample(rate/4+rate/10-1,rate))<1e-8,"taper ends silent");
    }
    check(render_probe_sample(5000,0)==0,"invalid rate");
    std::cout<<"Render probe checks passed\n";
}catch(const std::exception& e){std::cerr<<e.what()<<"\n";return 1;}}
